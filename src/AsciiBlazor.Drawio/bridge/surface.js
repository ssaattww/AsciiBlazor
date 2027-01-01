// WebView2 と公式 embed メッセージの接続だけを担当する。ファイル操作はC#側。
(() => {
    const native = window.chrome.webview;
    const origin = 'https://editor.asciiblazor.localhost';
    const frame = document.querySelector('iframe'), save = document.querySelector('#save');
    const status = document.querySelector('#status');
    const post = value => frame.contentWindow.postMessage(JSON.stringify(value), origin);
    let ready = false, model, pending = false;
    function load() { if (ready && model) { post({ action: 'load', xml: model }); model = null; } }
    function exportSvg(xml) {
        pending = true; save.disabled = true; status.textContent = '保存用の図を作成しています…';
        post({ action: 'export', format: 'xmlsvg', asText: true, embedImages: false, embedFonts: false, ...(xml ? { xml } : {}) });
    }
    document.querySelector('#cancel').onclick = () => native.postMessage({ event: 'exit' });
    save.onclick = () => exportSvg();
    native.addEventListener('message', event => {
        if (event.data?.event === 'open' && typeof event.data.model === 'string') { model = event.data.model; load(); }
        else if (!ready && event.data?.event === 'diagnostic' && typeof event.data.text === 'string') status.textContent = '図を開いています… '+event.data.text;
    });
    window.addEventListener('message', event => {
        if (event.origin !== origin || event.source !== frame.contentWindow || typeof event.data !== 'string') return;
        let msg; try { msg = JSON.parse(event.data); } catch { return; }
        switch (msg.event) {
            case 'init':
                if (!ready) {
                    ready = true;
                    native.postMessage({ event: 'ready' });
                    load();
                }
                break;
            case 'load': status.textContent = ''; save.disabled = false; break;
            case 'save': if (!pending) exportSvg(msg.xml); break;
            case 'exit': native.postMessage({ event: 'exit' }); break;
            case 'export':
                if (pending && msg.format === 'svg' && typeof msg.data === 'string') {
                    native.postMessage({ event: 'save', svg: msg.data }); pending = false;
                }
                break;
            case 'error': pending = false; save.disabled = false; status.textContent = '図を変換できませんでした。'; break;
        }
    });
    frame.src = origin + '/index.html?embed=1&proto=json&offline=1&stealth=1&local=1&spin=1&ui=kennedy&lang=ja&noSaveBtn=1';
})();
