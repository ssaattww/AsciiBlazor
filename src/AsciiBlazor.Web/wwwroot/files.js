// Browser File objects exist only for this user selection. No file is sent to a server.
export function choose(folder) {
    return new Promise((resolve, reject) => {
        const input = document.createElement("input");
        input.type = "file";
        if (folder) input.webkitdirectory = true; else input.accept = ".adoc";
        input.hidden = true;
        document.body.append(input);
        input.oncancel = () => { input.remove(); resolve(null); };
        input.onchange = () => {
            const files = Array.from(input.files || []);
            input.remove();
            resolve(files.length ? {
                manifest: () => files.map(f => ({ path: folder ? f.webkitRelativePath : f.name, size: f.size })),
                bytes: async i => new Uint8Array(await files[i].arrayBuffer())
            } : null);
        };
        try { input.click(); } catch (error) { input.remove(); reject(error); }
    });
}
export function download(name, bytes, type) {
    const url = URL.createObjectURL(new Blob([bytes], { type }));
    const link = document.createElement("a");
    link.href = url; link.download = name; link.click();
    setTimeout(() => URL.revokeObjectURL(url), 30_000);
}
