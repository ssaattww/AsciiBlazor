import { IncludeProcessor, Registry } from '../vendor/asciidoctor-4.4.0/index.js';

// Asciidoctor.js resolves attributes and parses include directives. Only a marker
// goes back into its parser; the retrieved source is inserted afterward as text.
export function createQuoteSlots() {
    const prefix = 'ABQUOTE' + crypto.randomUUID().replaceAll('-', '') + 'X';
    const tokens = new RegExp(prefix + '(\\d+)Z', 'g');
    const requests = [], localLines = new Map();
    class LocalInclude extends IncludeProcessor {
        process(doc, reader, target, attrs) {
            const attributes = Object.fromEntries(['lines', 'tag', 'tags'].filter(key => Object.hasOwn(attrs, key))
                .map(key => [key, attrs[key] ?? null]));
            const index = requests.push({ target, attributes }) - 1;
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
            const slots = [], overflow = [];
            for (const node of nodes) {
                const fragment = document.createDocumentFragment();
                let end = 0;
                for (const match of node.data.matchAll(tokens)) {
                    fragment.append(node.data.slice(end, match.index));
                    if(slots.length>=64){
                        const text=document.createTextNode('［引用数は1文書64件までです。］');
                        fragment.append(text);overflow.push(text);
                    }
                    else{
                        const text = document.createTextNode('');
                        fragment.append(text);
                        slots.push([text, Number(match[1])]);
                    }
                    end = match.index + match[0].length;
                }
                fragment.append(node.data.slice(end));
                node.replaceWith(fragment);
            }
            return {
                codePlacement(node) {
                    const quoteIndices=slots.flatMap(([text],i)=>node.contains(text)?[i]:[]);
                    // Overflow is a real quote location without an acquired result.
                    const excess=overflow.find(text=>node.contains(text));
                    if(excess)quoteIndices.push(64);
                    const text=quoteIndices.length===1?(excess??slots[quoteIndices[0]][0]):null;
                    const sole=text&&[...node.childNodes].every(n=>n===text||(n.nodeType===Node.TEXT_NODE&&!n.data));
                    return {quoteIndices,soleQuoteIndex:sole?quoteIndices[0]:null};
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
