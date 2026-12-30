// Serialized into the same opaque-origin frame as the text editor. All UI is
// created with DOM APIs; authored syntax is always a textarea value.
export function syntaxFrame({headerLine, empty}) {
    const targets = [...document.querySelectorAll('[data-edit-kind="heading"],[data-edit-kind="paragraph"]')];
    let port, panel, draft, selected;
    const text = (tag, value) => Object.assign(document.createElement(tag), { textContent: value });
    const button = (value, action) => {
        const b = text('button', value);
        b.type = 'button';
        b.addEventListener('click', action);
        return b;
    };
    const changed = () => draft && draft.input.value !== draft.original;
    const dirty = () => port?.postMessage(Boolean(changed()));
    function clear() {
        panel?.remove();
        if (selected) { selected.removeAttribute('aria-current'); selected.hidden = false; }
        panel = draft = selected = null;
        dirty();
    }
    function open(operation, target) {
        if (changed()) { draft.status.textContent = '現在の入力を適用するか、取り消してください。'; draft.input.focus(); return; }
        clear();
        selected = target;
        target?.setAttribute('aria-current', 'true');
        if (target && operation === 'replace') target.hidden = true;
        panel = document.createElement('section');
        panel.className = 'syntax-panel';
        panel.setAttribute('aria-label', operation === 'replace' ? '要素の構文編集' : '要素の追加');
        const input = document.createElement('textarea');
        input.setAttribute('aria-label', '要素の AsciiDoc 構文');
        input.spellcheck = false;
        const original = operation === 'replace' ? target.dataset.syntaxPrefix + target.textContent : '';
        input.value = original;
        const status = text('span', '');
        status.setAttribute('role','status');
        const picker = document.createElement('select');
        picker.setAttribute('aria-label', '要素の種類');
        const choices = [['','種類を選択'],['p','段落'],['= ','文書の題名'],['== ','見出し 1'],['=== ','見出し 2'],
            ['==== ','見出し 3'],['===== ','見出し 4'],['====== ','見出し 5'],['* ','箇条書き'],['. ','番号付きリスト']];
        const line = target ? Number(target.dataset.editLine) : -1;
        const canTitle = headerLine === null ? empty || operation === 'start' ||
            line === 0 && ['before','replace'].includes(operation) : operation === 'replace' && line === headerLine;
        for (const [value, name] of choices) if (value !== '= ' || canTitle) picker.add(new Option(name, value));
        const syncKind = () => {
            const prefix = input.value.match(/^(={1,6}|\*|\.) +/u)?.[1];
            picker.value = prefix ? prefix + ' ' : !input.value || input.value.includes('\n') ? '' : 'p';
        };
        syncKind();
        picker.addEventListener('change', () => {
            if (!picker.value) return;
            const prefix = picker.value === 'p' ? '' : picker.value;
            const body = input.value.replace(/^(?:={1,6}|\*|\.) +/u, '');
            // Use the first line's kind; manual multi-line drafts retain all their content.
            input.value = prefix + (body || (prefix.startsWith('=') ? '題名' : prefix ? '項目' : '本文'));
            if (!body) input.setSelectionRange(prefix.length, input.value.length);
            dirty();
        });
        const apply = () => {
            if (!input.value.trim()) { status.textContent = '構文を入力してください。'; input.focus(); return; }
            port?.postMessage('apply-element');
        };
        const cancel = () => { const origin = target ?? addStart; clear(); origin.focus(); };
        draft = { input, original, operation, line: target ? Number(target.dataset.editLine) : -1, status };
        input.addEventListener('input', () => { syncKind(); dirty(); });
        input.addEventListener('keydown', e => {
            if (e.isComposing) return;
            if (e.key === 'Escape') { e.preventDefault(); cancel(); }
            if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); apply(); }
        });
        panel.append(text('strong', operation === 'replace' ? '要素の構文' : '新しい要素'), picker, input,
            button('適用', apply), button('取消', cancel), status);
        if (target && operation === 'replace') {
            if (line !== headerLine) panel.append(button('この要素の前に追加', () => open('before', target)));
            panel.append(button('この要素の後に追加', () => open('after', target)));
        }
        if (target) operation === 'before' ? target.before(panel) : target.after(panel);
        else if (operation === 'start') addStart.after(panel);
        else addEnd.before(panel);
        input.focus();
    }
    const addStart = button(headerLine === null ? '文書の先頭に要素を追加' : '本文の先頭に要素を追加', () => open('start'));
    const addEnd = button('文書の末尾に要素を追加', () => open('end'));
    const displayedTitle = headerLine === null ? null : document.querySelector('h1');
    if (displayedTitle) displayedTitle.after(addStart); else document.body.prepend(addStart);
    document.body.append(addEnd);
    for (const el of targets) {
        el.tabIndex = 0; el.setAttribute('role','button');
        el.setAttribute('aria-label', '構文を編集：' + el.textContent + '（' + (Number(el.dataset.editLine)+1) + ' 行目）');
        el.addEventListener('click', () => open('replace', el));
        el.addEventListener('keydown', e => {
            if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); open('replace', el); }
        });
    }
    window.addEventListener('message', function connect(e) {
        if (e.source !== parent || e.data !== 'ascii-visual-connect' || !e.ports[0]) return;
        window.removeEventListener('message', connect);
        port = e.ports[0];
        port.onmessage = ({data, ports}) => {
            if (data === 'resume') { document.body.inert = false; return; }
            document.body.inert = true;
            ports[0]?.postMessage(changed() ? [{line: draft.line, operation: draft.operation, text: draft.input.value, part: 0}] : []);
        };
        dirty();
    });
    parent.postMessage('ascii-visual-ready', '*');
}
