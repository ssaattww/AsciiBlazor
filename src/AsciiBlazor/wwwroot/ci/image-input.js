// Hosted Windows CI fixture only. Observe the real input without setting values or generating events.
export function observe(dialog) {
    const input = dialog.querySelector('input[aria-label="代替テキスト"]');
    const source = dialog.querySelector('textarea');
    const records = [];
    const controller = new AbortController();
    let previous, frame;
    const record = (stage, data = null, trusted = null) => {
        records.push({utcMs: performance.timeOrigin + performance.now(), stage, data, trusted,
            value: input.value, raw: source.value, caret: input.selectionStart});
    };
    for (const type of ['keydown', 'beforeinput', 'input', 'blur']) {
        input.addEventListener(type, e => record(type, e.data ?? e.key ?? null, e.isTrusted),
            {capture: true, signal: controller.signal});
    }
    function painted() {
        const current = JSON.stringify([input.value, source.value]);
        if (current !== previous) { record('animationFrame'); previous = current; }
        frame = requestAnimationFrame(painted);
    }
    painted();
    return { finish() {
        controller.abort();
        cancelAnimationFrame(frame);
        record('closed');
        return records;
    } };
}
