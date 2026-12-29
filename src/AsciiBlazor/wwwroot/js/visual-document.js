import { Html5Converter } from '../vendor/asciidoctor-4.4.0/index.js';

// A marker exists only during this conversion. Static HTML and pasted markup cannot grant an edit slot.
export function visualMapping(source) {
    const lines = source.split(/\r\n|\r|\n/);
    const key = 'data-ab-' + crypto.randomUUID();
    const slots = new Map();
    const allowed = /^[\p{L}\p{N}（「『(][\p{L}\p{M}\p{N} （）「」『』()、。！？・，．,.!?]*$/u;
    function mark(html, tag, index, heading, node) {
        const line = lines[index];
        if (line === undefined || node.sourceLocation?.file || node.document.isNested()) return html;
        for (let p = node.parent; p && p.context !== 'document'; p = p.parent) {
            if (!['document', 'section', 'preamble'].includes(p.context)) return html;
        }
        const prefix = heading ? line.match(/^={1,6} +/)?.[0] : '';
        if (prefix === undefined || Boolean(prefix) !== heading) return html;
        const original = line.slice(prefix.length);
        if (!allowed.test(original) || original.endsWith(' ') || /^\d+\. /.test(original)) return html;
        const id = slots.size;
        slots.set(id, { line: index, prefix, original });
        return html.replace(tag, match => match + ' ' + key + '="' + id + '"');
    }
    class MappedHtml extends Html5Converter {
        async convert_embedded(n) {
            const html = await super.convert_embedded(n);
            return n.hasHeader() ? mark(html, /^<h1\b/, n.header?.sourceLocation?.lineno - 1, true, n) : html;
        }
        async convert_section(n) {
            return mark(await super.convert_section(n), /<h[1-6]\b/, n.sourceLocation?.lineno - 1, true, n);
        }
        async convert_paragraph(n) {
            const html = await super.convert_paragraph(n);
            return n.lines?.length === 1 && !n.hasTitle()
                ? mark(html, /<p\b/, n.sourceLocation?.lineno - 1, false, n) : html;
        }
    }
    const nodes = new Map();
    return {
        converter: MappedHtml,
        remember(input, output) {
            if (!input.hasAttribute(key)) return;
            const slot = slots.get(Number(input.getAttribute(key)));
            if (slot && input.childNodes.length === 1 && input.firstChild.nodeType === Node.TEXT_NODE &&
                input.textContent === slot.original) nodes.set(output, slot);
        },
        decorate() {
            const used = new Set(), duplicate = new Set(), result = [];
            for (const { line } of nodes.values()) {
                if (used.has(line)) duplicate.add(line);
                used.add(line);
            }
            for (const [node, slot] of nodes) {
                if (duplicate.has(slot.line)) continue;
                node.setAttribute('data-edit-line', String(slot.line));
                result.push(slot);
            }
            return result;
        }
    };
}

// This fixed program runs in a separate opaque-origin frame. Its only port returns text edits.
function frameEditor() {
    const controls = [...document.querySelectorAll('[data-edit-line]')];
    let port;
    function dirty() { port?.postMessage(controls.some(e => e.textContent !== e.dataset.original)); }
    for (const el of controls) {
        el.dataset.original = el.textContent;
        el.contentEditable = 'plaintext-only';
        el.setAttribute('role', 'textbox');
        el.setAttribute('aria-label', (el.tagName === 'P' ? '段落' : '見出し') + ' ' + (Number(el.dataset.editLine) + 1) + ' 行目');
        el.addEventListener('input', dirty);
        el.addEventListener('keydown', e => {
            if (e.isComposing) return;
            if (e.key === 'Escape') { el.textContent = el.dataset.original; dirty(); }
            if (e.key === 'Enter' || e.key === 'Escape') { e.preventDefault(); el.blur(); }
        });
        el.addEventListener('beforeinput', e => {
            if (['insertParagraph', 'insertLineBreak', 'insertFromDrop'].includes(e.inputType)) e.preventDefault();
        });
        el.addEventListener('drop', e => e.preventDefault());
    }
    window.addEventListener('message', function connect(e) {
        if (e.source !== parent || e.data !== 'ascii-visual-connect' || !e.ports[0]) return;
        window.removeEventListener('message', connect);
        port = e.ports[0];
        port.onmessage = ({ data, ports }) => {
            if (data === 'resume') { document.body.inert = false; return; }
            document.body.inert = true;
            const changed = controls.filter(el => el.textContent !== el.dataset.original);
            ports[0]?.postMessage(changed.map(el => ({ line: Number(el.dataset.editLine), text: el.innerText })));
        };
        dirty();
    });
    parent.postMessage('ascii-visual-ready', '*');
}

export function editableDocument(clean, baseCss, policy, mapping) {
    const slots = mapping.decorate();
    const nonce = crypto.randomUUID().replaceAll('-', '');
    const html = '<!doctype html><html lang="ja"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="' +
        policy + "; script-src 'nonce-" + nonce + "'; connect-src 'none'" + '"><style>' + baseCss +
        '[contenteditable]:focus{outline:2px solid #467ab2;outline-offset:2px}</style></head><body>' + clean.innerHTML +
        '<script nonce="' + nonce + '">(' + frameEditor.toString() + ')()</' + 'script></body></html>';
    return { html, slots };
}

const mounts = new WeakMap();
export function mountVisual(frame, html, dotnet, generation) {
    const existing = mounts.get(frame);
    if (existing?.generation === generation) return existing.controller;
    existing?.controller.close();
    const { port1, port2 } = new MessageChannel();
    const ready = new Promise((resolve) => {
        port1.onmessage = e => {
            if (typeof e.data !== 'boolean') return;
            resolve();
            dotnet.invokeMethodAsync('VisualDirty', generation, e.data).catch(() => {});
        };
    });
    function connect(e) {
        if (e.source !== frame.contentWindow || e.data !== 'ascii-visual-ready') return;
        window.removeEventListener('message', connect);
        frame.contentWindow.postMessage('ascii-visual-connect', '*', [port2]);
    }
    window.addEventListener('message', connect);
    frame.srcdoc = html;
    const controller = {
        read() {
            return new Promise((resolve, reject) => {
                const query = new MessageChannel();
                let expired = false;
                const timer = setTimeout(() => { expired = true; query.port1.close(); port1.postMessage('resume'); reject(Error('visual frame unavailable')); }, 5000);
                query.port1.onmessage = e => { clearTimeout(timer); query.port1.close(); resolve(e.data); };
                ready.then(() => { if (!expired) port1.postMessage(null, [query.port2]); });
            });
        },
        resume() { port1.postMessage('resume'); },
        close() {
            window.removeEventListener('message', connect);
            port1.close();
            if (mounts.get(frame)?.controller === controller) mounts.delete(frame);
        }
    };
    mounts.set(frame, { generation, controller });
    return controller;
}
