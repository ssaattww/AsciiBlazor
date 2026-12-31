// Used inside the preview frame. Never infer a cell from its displayed value alone:
// authored PSV rows, DOM order/sections and every cell must agree.
export function tableGrid(raw, table) {
    const lines=raw.split('\n'), open=lines.indexOf('|===');
    if(open<0 || lines.at(-1)!=='|===' || lines.indexOf('|===',open+1)!==lines.length-1)return null;
    let attr=-1, cols=null, explicitHeader=false, layout=true;
    for(let i=0;i<open;i++){
        if(/^\.[^\s.]/.test(lines[i])||/^\[\[[^\[\]]+\]\]$/.test(lines[i]))continue;
        const match=lines[i].match(/^\[(?:cols="([1-9]\d*(?:,[1-9]\d*)*)"(?=,|\]))?(?:,?options="(header)")?\]$/);
        if(!match||attr!==-1)return null;
        attr=i;cols=match[1]?.split(',').length;explicitHeader=!!match[2];
        if(match[1]&&!/^1(?:,1)*$/.test(match[1]))layout=false;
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
        const next=[...lines];
        if(axis==='row'){
            const i=rows[at]?.line??lines.length-1;
            next.splice(i,Number(remove),...(remove?[]:['|'.repeat(cols)]));
        }else{
            for(const {line,parts} of rows){
                const row=[...parts];row.splice(at,Number(remove),...(remove?[]:['']));next[line]='|'+row.join('|');
            }
            if(attr>=0&&next[attr].includes('cols="'))next[attr]=next[attr].replace(/cols="1(?:,1)*"/,'cols="'+Array(cols+(remove?-1:1)).fill('1').join(',')+'"');
        }
        return next.join('\n');
    }
    function cellAt(ri,ci){
        const row=rows[ri],part=row?.parts[ci];if(part===undefined||!row.plain[ci])return null;
        const start=lines.slice(0,row.line).reduce((n,s)=>n+s.length+1,0)+1+
            row.parts.slice(0,ci).reduce((n,s)=>n+s.length+1,0)+part.length-part.trimStart().length;
        return {start,value:part.trim()};
    }
    return {rows:rows.length,cols,head,layout,can,change,cellAt,rowLine:at=>rows[at]?.line??lines.length-1};
}
