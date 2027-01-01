// The shared Razor editor owns the dirty state. The browser owns the navigation prompt.
function confirmDeparture(event) {
    event.preventDefault();
    event.returnValue = true;
}
globalThis.asciiBrowserDeparture = dirty => {
    if (dirty) window.addEventListener("beforeunload", confirmDeparture);
    else window.removeEventListener("beforeunload", confirmDeparture);
};
