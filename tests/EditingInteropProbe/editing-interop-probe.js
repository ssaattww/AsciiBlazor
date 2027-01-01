import {prepareDocument} from './file-preview.js';
import {mountVisual} from './visual-document.js';

const waitFor=(doc,condition)=>new Promise((resolve,reject)=>{
    if(condition())return resolve();
    const observer=new MutationObserver(()=>{if(condition()){observer.disconnect();clearTimeout(timer);resolve();}});
    const timer=setTimeout(()=>{observer.disconnect();reject(Error('Editor did not reach expected state'));},10000);
    observer.observe(doc.body,{subtree:true,childList:true,attributes:true,characterData:true});
});
const key=(doc,key)=>doc.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key,bubbles:true,cancelable:true}));
const cases=[
    {name:'create-2x2',rows:2,cols:2},
    {name:'create-32x32',rows:32,cols:32},
    {name:'resize-3x3',rows:3,cols:3,resize:true},
    {name:'resize-32x32',rows:32,cols:32,resize:true},
    {name:'resize-1x1',rows:1,cols:1,resize:true}
];
const initTable='[cols="1,1",options="header"]\n|===\n|  名前 | 値 \n| 左 |右\n|===';
async function operation(dotnet,managed,trial,insertions){
    globalThis.__editingProbeManaged=managed;
    globalThis.__editingProbeCalls=[];
    const source=trial.resize?'= T\n\n'+initTable+'\n\nNeighbor':'= T\n\nLeftRight\n\nNeighbor';
    const units=await dotnet.invokeMethodAsync('ProbeUnits',source);
    const view=await prepareDocument(source,true,true,'',null,units);
    const f=document.createElement('iframe');f.allow='focus-without-user-activation *';
    f.style='width:900px;height:500px';f.sandbox.add('allow-scripts','allow-same-origin');document.body.append(f);
    const ctrl=mountVisual(f,view.editable(true,[],insertions).html,dotnet,1);
    try{
        await ctrl.read();ctrl.resume();const d=f.contentDocument;
        await waitFor(d,()=>!d.body.inert);
        const host=d.querySelector('[data-live-line="2"]');
        host.focus();key(d,'Enter');
        const input=d.querySelector('textarea');
        if(!input)throw Error('Source field missing');
        if(trial.resize){input.setSelectionRange(0,0);key(d,'ContextMenu');}
        else{
            input.setSelectionRange(4,4);key(d,'ContextMenu');
            const select=d.querySelector('select');select.value='insert:table';select.dispatchEvent(new Event('change'));
        }
        const selector=trial.resize?'.table-options':'.insert-table';
        const form=d.querySelector(selector);
        if(!form)throw Error('Table form missing');
        const [rows,cols]=form.querySelectorAll('input[type=number]');
        rows.value=String(trial.rows);cols.value=String(trial.cols);
        if(trial.resize&&trial.rows===1){
            rows.dispatchEvent(new Event('input'));cols.dispatchEvent(new Event('input'));
            form.querySelector('[type=checkbox]').checked=true;
        }
        const start=performance.now();
        form.querySelector('button').click();
        await waitFor(d,()=>!form.isConnected);
        if(trial.resize)d.activeElement.blur();
        const done=()=>[...d.querySelectorAll('table')].some(table=>table.rows.length===trial.rows&&table.rows[0].cells.length===trial.cols);
        await waitFor(d,done);
        const domMs=performance.now()-start;
        // The next animation frame is recorded separately from DOM readiness.
        await new Promise(resolve=>requestAnimationFrame(resolve));
        const frameMs=performance.now()-start;
        const edits=await ctrl.read();
        if(edits.length!==1||!edits[0].text.includes('セル')&&trial.rows!==1)throw Error('Missing authored table edit');
        const raw=edits[0].text,calls=globalThis.__editingProbeCalls;
        if(calls.length!==Number(managed))throw Error('Unexpected generation calls '+calls.length);
        return {domMs,frameMs,raw,calls};
    }finally{ctrl.close();f.remove();}
}
const median=values=>{
    const sorted=values.toSorted((a,b)=>a-b);
    return (sorted[Math.floor((sorted.length-1)/2)]+sorted[Math.floor(sorted.length/2)])/2;
};
const p95=values=>values.toSorted((a,b)=>a-b)[Math.ceil(values.length*.95)-1];
export async function measure(dotnet,insertions){
    const result=[];
    for(const trial of cases){
        const a=[[],[]];let expected;
        for(let i=0;i<34;i++)for(const k of i%2?[1,0]:[0,1]){
            const v=await operation(dotnet,k===1,trial,insertions);
            expected??=v.raw;if(v.raw!==expected)throw Error('Changed authored bytes: '+trial.name);
            if(i>=4)a[k].push({domMs:v.domMs,frameMs:v.frameMs,calls:v.calls});
        }
        result.push({name:trial.name,rawBytes:new TextEncoder().encode(expected).length,
            variants:a.map((samples,k)=>({managed:k===1,
                domP50:median(samples.map(v=>v.domMs)),domP95:p95(samples.map(v=>v.domMs)),
                frameP50:median(samples.map(v=>v.frameMs)),frameP95:p95(samples.map(v=>v.frameMs)),samples}))});
    }
    return {environment:navigator.userAgent,iterations:30,result};
}
