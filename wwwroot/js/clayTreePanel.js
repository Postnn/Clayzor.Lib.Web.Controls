const panels = new WeakMap();
const widthProperty = "--clay-tree-pane-width";

export function attach(layout, pane, separator) {
    detach(layout);
    const listeners = new AbortController();
    const { signal } = listeners;
    let activePointer = null;
    let preferredWidth = null;

    function limits() {
        const width = layout.getBoundingClientRect().width;
        return { width, min: 208, max: width - separator.getBoundingClientRect().width - 240 };
    }

    function sync() {
        const { width, min, max } = limits();
        if (min > max || !separator.getClientRects().length)
            return;

        if (preferredWidth !== null)
            layout.style.setProperty(widthProperty, Math.max(min, Math.min(preferredWidth, max)) + "px");

        const percent = value => String(Math.round(value * 100 / width));
        separator.setAttribute("aria-valuemin", percent(min));
        separator.setAttribute("aria-valuemax", percent(max));
        separator.setAttribute("aria-valuenow", percent(pane.getBoundingClientRect().width));
    }

    function resize(width) {
        preferredWidth = width;
        sync();
    }

    function reset() {
        preferredWidth = null;
        layout.style.removeProperty(widthProperty);
        sync();
    }

    separator.addEventListener("pointerdown", event => {
        if (event.button !== 0 || activePointer !== null)
            return;

        activePointer = event.pointerId;
        separator.setPointerCapture(event.pointerId);
        separator.focus({ preventScroll: true });
        event.preventDefault();
    }, { signal });

    separator.addEventListener("pointermove", event => {
        if (event.pointerId === activePointer)
            resize(event.clientX - layout.getBoundingClientRect().left - separator.offsetWidth / 2);
    }, { signal });

    separator.addEventListener("lostpointercapture", event => {
        if (event.pointerId === activePointer)
            activePointer = null;
    }, { signal });

    separator.addEventListener("dblclick", reset, { signal });
    separator.addEventListener("keydown", event => {
        const { min, max } = limits();
        if (max < min)
            return;

        const current = pane.getBoundingClientRect().width;
        switch (event.key) {
            case "ArrowLeft": resize(current - 16); break;
            case "ArrowRight": resize(current + 16); break;
            case "Home": resize(min); break;
            case "End": resize(max); break;
            case "Enter": reset(); break;
            default: return;
        }
        event.preventDefault();
    }, { signal });

    const observer = new ResizeObserver(sync);
    observer.observe(layout);
    panels.set(layout, { listeners, observer });
    sync();
}

export function detach(layout) {
    const panel = panels.get(layout);
    if (!panel)
        return;

    panel.listeners.abort();
    panel.observer.disconnect();
    panels.delete(layout);
}
