window.ClayFormHelp = (() => {
    let registered = false;

    function register() {
        if (registered) return;
        registered = true;
        document.addEventListener("keydown", event => {
            if (event.key !== "F1" || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return;
            const candidates = [...document.querySelectorAll(".clay-form-help")]
                .filter(element => element.getClientRects().length > 0 && !element.disabled);
            const target = candidates[candidates.length - 1];
            if (!target) return;
            event.preventDefault();
            target.click();
        });
    }

    return { register };
})();
