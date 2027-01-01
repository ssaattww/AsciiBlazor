param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
function Change([string]$relative,[string]$old,[string]$new) {
    $path = Join-Path $Root $relative
    $text = [IO.File]::ReadAllText($path)
    if ($text.Split([string[]]@($old),[StringSplitOptions]::None).Length -ne 2) { throw "Probe patch anchor missing or ambiguous: $relative / $old" }
    [IO.File]::WriteAllText($path,$text.Replace($old,$new),[Text.UTF8Encoding]::new($false))
}
$base='src/AsciiBlazor'
Change "$base/MainPage.xaml" 'xmlns:components="clr-namespace:AsciiBlazor.Components"' 'xmlns:components="clr-namespace:AsciiBlazor.Components" xmlns:pages="clr-namespace:AsciiBlazor.Components.Pages"'
Change "$base/MainPage.xaml" 'components:Routes' 'pages:EditingInteropProbe'
$preview="$base/wwwroot/js/file-preview.js"
Change $preview '    // Keep parser metadata separate' '    if(mapping)mapping.structure.probeManaged=globalThis.__editingProbeManaged===true; // Measurement only
    // Keep parser metadata separate'
$syntax="$base/wwwroot/js/syntax-frame.js"
Change $syntax 'headerLine, empty, tailTableContext, insertions: catalog' 'headerLine, empty, tailTableContext, insertions: catalog, probeManaged'
Change $syntax '    const pending = new Map();' @'
    const pending = new Map();
    let probeCallback;
    function probeTable(source,rows,cols,submit){
        probeCallback=submit;
        port.postMessage({type:'probe-table',source,rows,cols});
    }
'@
Change $syntax '                const lines=Array.from({length:rows}' "                if(probeManaged){probeTable(null,rows,cols,submit);return;}$( [Environment]::NewLine )                const lines=Array.from({length:rows}"
Change $syntax '            const data=Array.from({length:r}' "            if(probeManaged){probeTable(source,r,c,raw=>{setText(raw,0);off();input.focus();});return;}$( [Environment]::NewLine )            const data=Array.from({length:r}"
Change $syntax "            if(data?.type==='colored-code'){" @'
            if(data?.type==='probe-table-result'){
                const submit=probeCallback;probeCallback=null;
                if(submit&&typeof data.raw==='string')submit(data.raw);
                return;
            }
            if(data?.type==='colored-code'){
'@
$visual="$base/wwwroot/js/visual-document.js"
Change $visual '        port1.onmessage = e => {' @'
        port1.onmessage = e => {
            if(e.data?.type==='probe-table'){
                const {source,rows,cols}=e.data,start=performance.now();
                dotnet.invokeMethodAsync('ProbeTableSource',source,rows,cols).then(result=>{
                    const bytes=value=>new TextEncoder().encode(JSON.stringify(value)).length;
                    globalThis.__editingProbeCalls.push({roundTripMs:performance.now()-start,microseconds:result.microseconds,
                        requestBytes:bytes([source,rows,cols]),responseBytes:bytes(result)});
                    port1.postMessage({type:'probe-table-result',raw:result.text});
                });
                return;
            }
'@
Copy-Item (Join-Path $PSScriptRoot 'ProbeTable.cs') (Join-Path $Root "$base/Preview/ProbeTable.cs")
Copy-Item (Join-Path $PSScriptRoot 'EditingInteropProbe.razor') (Join-Path $Root "$base/Components/Pages/EditingInteropProbe.razor")
Copy-Item (Join-Path $PSScriptRoot 'editing-interop-probe.js') (Join-Path $Root "$base/wwwroot/js/editing-interop-probe.js")
