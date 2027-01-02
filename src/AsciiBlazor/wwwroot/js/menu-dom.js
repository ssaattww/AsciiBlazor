// KeyboardEventArgs cannot cancel individual browser keys asynchronously; FocusEventArgs omits relatedTarget.
export function bindMenu(nav, receiver) {
    nav.addEventListener('keydown', event => {
        if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
        if (['ArrowLeft','ArrowRight','ArrowUp','ArrowDown'].includes(event.key) ||
            (event.key === 'Escape' && nav.querySelector('[aria-expanded="true"]'))) event.preventDefault();
    });
    nav.addEventListener('focusout', event => {
        const group = event.target.closest('.menu-group');
        if (!group || group.contains(event.relatedTarget)) return;
        // Hiding a focused command dispatches focusout during a WASM render. Notify after that render unlocks the heap.
        queueMicrotask(() => {
            if (nav.isConnected && !group.contains(group.ownerDocument.activeElement))
                receiver.invokeMethodAsync('LeaveGroup', group.dataset.menu);
        });
    });
}
