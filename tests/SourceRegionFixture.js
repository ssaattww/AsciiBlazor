const fence=/^(?:--|-{4,}|\.{4,}|_{4,}|\*{4,}|={4,}|\+{4,}|\/{4,}|[|!,:]={3,})$/;
const directive=/^(?:\/[\/]|:[^\s:]+:|(?:include|ifn?def|ifeval|endif|toc)::|\[.*\]$|\.[^\s.])/;
export function physicalUnits(lines) {
    const units=[];
    for(let i=0;i<lines.length;){
        if(!lines[i].trim()){i++;continue;}
        const start=i,mark=lines[i++];
        if(fence.test(mark)){
            const end=lines.indexOf(mark,i);
            if(end>=i)i=end+1;
        }else if(!directive.test(mark)){
            while(i<lines.length&&lines[i].trim()&&!fence.test(lines[i])&&!directive.test(lines[i])&&!/^={1,6} /.test(lines[i]))i++;
        }
        units.push([start,i]);
    }
    return units;
}
