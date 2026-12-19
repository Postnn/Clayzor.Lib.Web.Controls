window.ClayFormHelp = window.ClayFormHelp || (() => {
    let registered = false;
    const visible = element => element.getClientRects().length > 0 && !element.disabled;

    function currentTarget() {
        const candidates = [...document.querySelectorAll(".clay-form-help")].filter(visible);
        const modals = [...new Set([...document.querySelectorAll('.mud-dialog-container, [aria-modal="true"]')]
            .map(element => element.closest(".mud-dialog-container") ?? element))]
            .filter(visible);
        const modal = modals.at(-1);
        if (modal) return candidates.filter(candidate => modal.contains(candidate)).at(-1) ?? null;

        const form = document.activeElement?.closest(".clay-entity-form, [data-clay-edit-scope], form");
        return (form ? candidates.filter(candidate => form.contains(candidate)).at(-1) : null) ?? candidates.at(-1) ?? null;
    }

    function register() {
        if (registered) return;
        registered = true;
        document.addEventListener("keydown", event => {
            if (event.key !== "F1" || event.repeat || event.defaultPrevented ||
                event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
            const target = currentTarget();
            if (!target) return;
            event.preventDefault();
            target.click();
        });
    }

    return { register };
})();
