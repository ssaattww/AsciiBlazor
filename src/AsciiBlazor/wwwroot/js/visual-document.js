import { syntaxFrame } from './syntax-frame.js';
import { Html5Converter } from '../vendor/asciidoctor-4.4.0/index.js';

// Read only plain PSV tables. Each separator in the source must account for exactly
// one cell in the parser, in the rendered order and at the parser's source line.
function tableSlots(table, lines, allowed) {
    const start = table.sourceLocation?.lineno - 1;
    if (lines[start] !== '|===') return null;
    const ranges = [];
    let line = start + 1;
    for (; line < lines.length && lines[line] !== '|==='; line++) {
        const row = lines[line];
        if (row === '') continue;
        if (!row.startsWith('|')) return null;
        let cursor = 0, part = 0;
        for (const raw of row.slice(1).split('|')) {
            const original = raw.trim();
            const padding = raw.length - raw.trimStart().length;
            if (!original || !allowed.test(original)) return null;
            ranges.push({ line, part: ++part, offset: cursor + 1 + padding, original, prefix: '', kind: 'cell' });
            cursor += raw.length + 1;
        }
    }
    if (line === lines.length) return null;
    let index = 0;
    for (const [, rows] of table.rows.bySection()) {
        for (const row of rows) for (const cell of row) {
            const slot = ranges[index++];
            if (!slot || cell.style || cell.rowspan || cell.colspan || cell.sourceLocation?.file ||
                cell.sourceLocation?.lineno !== slot.line + 1 || cell.text !== slot.original) return null;
        }
    }
    return index === ranges.length ? ranges : null;
}

// A marker exists only during this conversion. Static HTML and pasted markup cannot grant an edit slot.
export function visualMapping(source) {
    const lines = source.split(/\r\n|\r|\n/);
    const structure = { headerLine: null, bodyStartLine: 0, empty: source.trim() === '' };
    const key = 'data-ab-' + crypto.randomUUID();
    const slots = new Map();
    const allowed = /^[\p{L}\p{N}（「『(][\p{L}\p{M}\p{N} （）「」『』()、。！？・，．,.!?]*$/u;
    function local(node) {
        if (node.sourceLocation?.file || node.document.isNested()) return false;
        for (let p = node.parent; p && p.context !== 'document'; p = p.parent)
            if (!['section', 'preamble'].includes(p.context)) return false;
        return true;
    }
    function register(slot) {
        const id = slots.size;
        slots.set(id, slot);
        return id;
    }
    function mark(html, tag, index, heading, node) {
        const line = lines[index];
        const quote = !heading && node.parent?.context === 'quote' &&
            lines[node.parent.sourceLocation?.lineno - 1] === '____';
        if (line === undefined || !(quote ? local(node.parent) && !node.sourceLocation?.file : local(node))) return html;
        const prefix = heading ? line.match(/^={1,6} +/)?.[0] : '';
        if (prefix === undefined || Boolean(prefix) !== heading) return html;
        const original = line.slice(prefix.length);
        if (!allowed.test(original) || original.endsWith(' ') || /^\d+\. /.test(original)) return html;
        const id = register({ line: index, prefix, original, part: 0, offset: 0,
            kind: quote ? 'quote' : heading ? 'heading' : 'paragraph' });
        return html.replace(tag, match => match + ' ' + key + '="' + id + '"');
    }
    class MappedHtml extends Html5Converter {
        async convert_embedded(n) {
            if (n.hasHeader()) {
                structure.headerLine = (n.header?.sourceLocation?.lineno ?? 1) - 1;
                // Insert before the first body block's attributes, never before the document header.
                const firstBody = n.getBlocks()[0];
                const stop = firstBody ? (firstBody.sourceLocation?.lineno ?? 1) - 1 : lines.length;
                let line = structure.headerLine + 1;
                while (line < stop && lines[line]?.trim() !== '') line++;
                structure.bodyStartLine = line < stop ? line + 1 : firstBody ? null : lines.length;
            }
            const html = await super.convert_embedded(n);
            return n.hasHeader() ? mark(html, /^<h1\b/, n.header?.sourceLocation?.lineno - 1, true, n) : html;
        }
        async convert_section(n) {
            return mark(await super.convert_section(n), /<h[1-6]\b/, n.sourceLocation?.lineno - 1, true, n);
        }
        async convert_table(n) {
            const html = await super.convert_table(n);
            if (!local(n)) return html;
            const ranges = tableSlots(n, lines, allowed);
            if (!ranges?.length) return html;
            const template = document.createElement('template');
            template.innerHTML = html;
            const table = template.content.firstElementChild;
            if (table?.tagName !== 'TABLE') return html;
            const cells = [...table.rows].flatMap(row => [...row.cells]);
            if (ranges.length !== cells.length) return html;
            for (const [i, cell] of cells.entries()) {
                const label = cell.childNodes.length === 1 && cell.firstElementChild?.tagName === 'P'
                    ? cell.firstElementChild : cell;
                if (label.childNodes.length !== 1 || label.firstChild.nodeType !== Node.TEXT_NODE ||
                    label.textContent !== ranges[i].original) return html;
                label.setAttribute(key, register(ranges[i]));
            }
            return template.innerHTML;
        }
        async convert_paragraph(n) {
            const html = await super.convert_paragraph(n);
            return n.lines?.length === 1 && !n.hasTitle()
                ? mark(html, /<p\b/, n.sourceLocation?.lineno - 1, false, n) : html;
        }
    }
    const nodes = new Map();
    return {
        converter: MappedHtml, structure,
        remember(input, output) {
            if (!input.hasAttribute(key)) return;
            const slot = slots.get(Number(input.getAttribute(key)));
            if (slot && input.childNodes.length === 1 && input.firstChild.nodeType === Node.TEXT_NODE &&
                input.textContent === slot.original) nodes.set(output, slot);
        },
        decorate() {
            const used = new Set(), duplicate = new Set(), result = [];
            for (const { line, part } of nodes.values()) {
                const id = line + ':' + part;
                if (used.has(id)) duplicate.add(id);
                used.add(id);
            }
            for (const [node, slot] of nodes) {
                if (duplicate.has(slot.line + ':' + slot.part)) continue;
                node.dataset.editPart = String(slot.part);
                node.dataset.editKind = slot.kind;
                node.dataset.syntaxPrefix = slot.prefix;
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
        const label = { heading: '見出し', paragraph: '段落', cell: '表のセル', quote: '引用本文' }[el.dataset.editKind];
        el.setAttribute('aria-label', label + ' ' + (Number(el.dataset.editLine) + 1) + ' 行目' +
            (el.dataset.editKind === 'cell' ? ' ' + el.dataset.editPart + ' 番目' : ''));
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
            ports[0]?.postMessage(changed.map(el => ({ line: Number(el.dataset.editLine), part: Number(el.dataset.editPart), text: el.innerText })));
        };
        dirty();
    });
    parent.postMessage('ascii-visual-ready', '*');
}

export function editableDocument(clean, baseCss, policy, mapping, syntax = false) {
    const slots = mapping.decorate();
    const nonce = crypto.randomUUID().replaceAll('-', '');
    const html = '<!doctype html><html lang="ja"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="' +
        policy + "; script-src 'nonce-" + nonce + "'; connect-src 'none'" + '"><style>' + baseCss +
        '.syntax-panel{display:flex;align-items:center;gap:.4em;flex-wrap:wrap;border-inline-start:3px solid #467ab2;padding:.6em .8em;margin:.5em 0;background:#f5f9fd}.syntax-panel button,.syntax-panel select{font:inherit;padding:.15em .45em}.syntax-panel textarea:focus{outline:2px solid #467ab2;outline-offset:0}.syntax-panel textarea{display:block;width:100%;min-height:4em;box-sizing:border-box;font:1rem/1.5 monospace}[data-edit-line][role=button]{cursor:pointer}[aria-current=true]{outline:2px solid #467ab2}' +
        '[contenteditable]:focus{outline:2px solid #467ab2;outline-offset:2px}</style></head><body>' + clean.innerHTML +
        '<script nonce="' + nonce + '">(' + (syntax ? syntaxFrame : frameEditor).toString() + ')(' + (syntax ? JSON.stringify(mapping.structure) : '') + ')</' + 'script></body></html>';
    return { html, slots, headerLine: mapping.structure.headerLine, bodyStartLine: mapping.structure.bodyStartLine };
}

const mounts = new WeakMap();
export function mountVisual(frame, html, dotnet, generation) {
    const existing = mounts.get(frame);
    if (existing?.generation === generation) return existing.controller;
    existing?.controller.close();
    const { port1, port2 } = new MessageChannel();
    const ready = new Promise((resolve) => {
        port1.onmessage = e => {
            if (e.data === 'apply-element') { dotnet.invokeMethodAsync('ApplyElementSyntax', generation).catch(() => {}); return; }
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
