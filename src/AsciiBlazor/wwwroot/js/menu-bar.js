// Keep the navigation in the host page; sandboxed document frames have their own keys.
const activeTitle = bar => bar.querySelector('.menu-title[aria-expanded="true"]');
const titles = bar => [...bar.querySelectorAll('.menu-title:enabled')];
const commands = title => [...title.nextElementSibling.querySelectorAll('button:enabled')];

function changeMenu(bar, title) {
    activeTitle(bar)?.setAttribute('aria-expanded', 'false');
    title?.setAttribute('aria-expanded', 'true');
}

document.addEventListener('click', event => {
    const bar = document.querySelector('.app-menu');
    if (!bar) return;
    const title = event.target.closest('.menu-title');
    if (title && bar.contains(title)) {
        changeMenu(bar, activeTitle(bar) === title ? null : title);
    } else {
        changeMenu(bar, null);
    }
});

document.addEventListener('focusout', event => {
    const bar = event.target.closest('.app-menu');
    const open = bar && activeTitle(bar);
    if (open && !open.parentElement.contains(event.relatedTarget)) changeMenu(bar, null);
});

document.addEventListener('keydown', event => {
    const bar = event.target.closest('.app-menu');
    if (!bar || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
    const title = event.target.closest('.menu-group')?.querySelector('.menu-title');
    if (!title || title.disabled) return;
    const open = activeTitle(bar);
    switch (event.key) {
        case 'ArrowLeft':
        case 'ArrowRight': {
            const headings = titles(bar);
            const step = event.key === 'ArrowRight' ? 1 : -1;
            const next = headings[(headings.indexOf(title) + step + headings.length) % headings.length];
            next.focus();
            if (open) changeMenu(bar, next);
            break;
        }
        case 'ArrowUp':
        case 'ArrowDown': {
            if (open !== title) changeMenu(bar, title);
            const items = commands(title);
            const step = event.key === 'ArrowDown' ? 1 : -1;
            const index = items.indexOf(event.target);
            const next = index < 0 ? (step > 0 ? 0 : items.length - 1) : (index + step + items.length) % items.length;
            items[next]?.focus();
            break;
        }
        case 'Escape':
            if (!open) return;
            changeMenu(bar, null);
            open.focus();
            break;
        default: return;
    }
    event.preventDefault();
});
