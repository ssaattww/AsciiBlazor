import { IncludeProcessor, Registry } from '../vendor/asciidoctor-4.4.0/index.js';

// Asciidoctor.js resolves attributes and parses include directives. Only a marker
// goes back into its parser; the retrieved source is inserted afterward as text.
export function createQuoteSlots() {
    const prefix = 'ABQUOTE' + crypto.randomUUID().replaceAll('-', '') + 'X';
    const tokens = new RegExp(prefix + '(\\d+)Z', 'g');
    const requests = [], localLines = new Map();
    class LocalInclude extends IncludeProcessor {
        process(doc, reader, target, attrs) {
            if (requests.length >= 64) {
                reader.pushInclude('［引用数は1文書64件までです。］', 'placeholder.txt');
                return;
            }
            const keys = ['lines', 'tag', 'tags'].filter(key => Object.hasOwn(attrs, key));
            const selector = keys.length === 1 ? keys[0] : '';
            const index = requests.push({ target, selector, value: attrs[selector] || '' }) - 1;
            const marker=prefix+index+'Z';
            // The reader has consumed the directive: lineno now points at the
            // following line. Record only directives in this local document.
            if(!reader.file && reader.lineno>=2)localLines.set(marker,reader.lineno-2);
            reader.pushInclude(marker, 'placeholder.txt');
        }
    }
    return {
        localLine: marker=>localLines.get(marker),
        registry: new Registry({ citations: registry => registry.includeProcessor(LocalInclude) }),
        bind(container) {
            const walker = document.createTreeWalker(container, NodeFilter.SHOW_TEXT);
            const nodes = [];
            while (walker.nextNode()) if (walker.currentNode.data.includes(prefix)) nodes.push(walker.currentNode);
            const slots = [];
            for (const node of nodes) {
                const fragment = document.createDocumentFragment();
                let end = 0;
                for (const match of node.data.matchAll(tokens)) {
                    fragment.append(node.data.slice(end, match.index));
                    const text = document.createTextNode('');
                    fragment.append(text);
                    slots.push([text, Number(match[1])]);
                    end = match.index + match[0].length;
                }
                fragment.append(node.data.slice(end));
                node.replaceWith(fragment);
            }
            return {
                codeHint(node, hints) {
                    const parts = slots.map(([text], i) => ({text, hint:hints[i]})).filter(part=>node.contains(part.text));
                    const part = parts.length===1 ? parts[0] : null;
                    const sole = part && [...node.childNodes].every(n => n === part.text || (n.nodeType === Node.TEXT_NODE && !n.data));
                    return {quoteExtension:sole && part.hint ? part.hint : null, hasFailedQuote:parts.some(p=>p.hint==null)};
                },
                lines: slots.map(([, index]) => localLines.get(prefix+index+'Z') ?? null),
                requests: slots.map(([, index]) => requests[index]),
                fill(results) {
                    slots.forEach(([text, index], i) => {
                        const target=requests[index].target;
                        text.data = results[i] ?? ('［' + (target.includes('://')?'外部引用':target) + ': 引用元を取得できません。］');
                    });
                }
            };
        }
    };
}
