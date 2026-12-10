(() => {
    const margin = 8;
    const clamp = tooltip => {
        const left = Number.parseFloat(tooltip.style.left);
        if (!Number.isFinite(left)) return;
        const width = tooltip.getBoundingClientRect().width;
        const availableWidth = document.documentElement.clientWidth;
        const clamped = Math.max(margin, Math.min(left, availableWidth - width - margin));
        if (Math.abs(clamped - left) > 0.5)
            tooltip.style.left = `${clamped}px`;
    };
    const shiftProperty = "--clay-picker-shift-y";
    const clampPicker = popover => {
        if (!Number.isFinite(Number.parseFloat(popover.style.top))) return;

        const bounds = popover.getBoundingClientRect();
        const currentShift = Number.parseFloat(popover.style.getPropertyValue(shiftProperty)) || 0;
        const anchorTop = bounds.top - currentShift;
        const availableHeight = document.documentElement.clientHeight;
        const clampedTop = Math.max(margin, Math.min(anchorTop, availableHeight - bounds.height - margin));
        const nextShift = clampedTop - anchorTop;
        // Leave the native coordinates to MudBlazor, which observes changes to the popover.
        if (Math.abs(nextShift - currentShift) > 0.5)
            popover.style.setProperty(shiftProperty, nextShift + "px");
    };
    let pickerFrame = 0;
    const clampAll = () => {
        document.querySelectorAll(".mud-tooltip.mud-popover-open").forEach(clamp);
        if (pickerFrame) return;

        pickerFrame = requestAnimationFrame(() => {
            pickerFrame = 0;
            document.querySelectorAll(".mud-popover.mud-popover-open:has(.mud-picker-container)").forEach(clampPicker);
        });
    };
    const observer = new MutationObserver(clampAll);
    observer.observe(document.body, { childList: true, subtree: true, attributes: true, attributeFilter: ["style", "class"] });
    window.addEventListener("resize", clampAll);
    window.addEventListener("scroll", clampAll, true);
})();
