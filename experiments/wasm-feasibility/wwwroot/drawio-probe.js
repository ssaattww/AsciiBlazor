// Test-only browser boundary. The official editor is served from a separate loopback origin.
const origin = "http://127.0.0.1:41862";
let session;
export function close() {
    if (session) window.removeEventListener("message", session.receive);
    session = undefined;
}
export function open(frame, host, model) {
    close();
    const post = body => frame.contentWindow.postMessage(JSON.stringify(body), origin);
    let sent = false, pending = false;
    const receive = async event => {
        if (event.source !== frame.contentWindow || event.origin !== origin || typeof event.data !== "string") return;
        let message; try { message = JSON.parse(event.data); } catch { return; }
        if (message.event === "init" && !sent) { sent = true; post({action:"load",xml:model}); }
        if (message.event === "load" && sent) await host.invokeMethodAsync("Loaded");
        if (message.event === "export" && pending && message.format === "svg" && typeof message.data === "string") {
            pending = false; await host.invokeMethodAsync("Exported", message.data);
        }
    };
    session = {receive, save: () => { pending = true; post({action:"export",format:"xmlsvg",asText:true,embedImages:false,embedFonts:false}); }};
    window.addEventListener("message", receive);
    frame.src = origin + "/index.html?embed=1&proto=json&offline=1&stealth=1&local=1&ui=kennedy&lang=ja&noSaveBtn=1";
}
export function save() { session?.save(); }
