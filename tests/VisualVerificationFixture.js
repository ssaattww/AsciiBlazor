// Browser fixtures receive parser slots instead of the .NET host. Build the same
// verification inputs; DocumentQuoteChecks tests the actual managed factory.
export function visualVerification(source, edits, previous) {
    const checks=edits.map(edit=>{
        const slot=previous.find(s=>s.line===edit.line&&(s.part??0)===(edit.part??0));
        if(!slot)throw Error('Unmapped fixture edit');
        return {line:edit.line,part:edit.part??0,text:edit.text,prefix:slot.prefix,kind:slot.kind};
    });
    return {source:source.replace(/^\uFEFF/,''),live:checks.some(c=>c.kind==='list-text'||c.kind==='block-text'),checks};
}
