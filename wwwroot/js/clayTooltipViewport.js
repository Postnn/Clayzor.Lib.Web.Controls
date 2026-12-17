(() => {
    // Один слой для обрезанного текста, включая узлы с пользовательскими шаблонами.
    const sensitive = 'input[type="password"], [data-draft-exclude], [data-clay-sensitive], [autocomplete*="password"], [autocomplete="one-time-code"]';
    const field = 'input:not([type]), input[type="text"], input[type="search"], input[type="email"], input[type="tel"], textarea';
    const textOf = el => {
        if (!el.clientWidth || el.closest(sensitive)) return "";
        if (el.matches(".clay-select-button")) {
            const input = el.closest(".clay-select-field")?.querySelector(".clay-select-input");
            return (input && textOf(input)) || el.getAttribute("aria-label");
        }
        if (el.scrollWidth <= el.clientWidth && el.scrollHeight <= el.clientHeight + 1) return "";
        const style = getComputedStyle(el);
        if (style.webkitTextSecurity && style.webkitTextSecurity !== "none") return "";
        if (el.matches(field)) return el.value;
        if ((style.textOverflow === "ellipsis" || el.hasAttribute("data-clay-tree-caption")) && !el.querySelector(sensitive))
            return el.innerText?.trim() ?? "";
        return "";
    };

    let anchor, hint, timer;
    function hideHint() {
        clearTimeout(timer);
        hint?.remove();
        anchor = hint = null;
    }
    function showHint() {
        if (!anchor?.isConnected) return hideHint();
        const text = textOf(anchor);
        if (!text) return hideHint();
        hint = document.createElement("div");
        hint.className = "mud-tooltip clay-overflow-tooltip";
        hint.setAttribute("role", "tooltip");
        hint.textContent = text;
        document.body.appendChild(hint);
        const box = anchor.getBoundingClientRect();
        const x = Math.min(box.left, document.documentElement.clientWidth - hint.offsetWidth - 8);
        const y = box.bottom + 5 + hint.offsetHeight <= window.innerHeight - 8
            ? box.bottom + 5 : box.top - hint.offsetHeight - 5;
        hint.style.left = Math.max(8, x) + "px";
        hint.style.top = Math.max(8, y) + "px";
    }
    function inspect(event) {
        hideHint();
        for (let el = event.target; el && el !== document.body; el = el.parentElement) {
            if (el.hasAttribute("title") || el.closest(".mud-tooltip-root")) break;
            if (textOf(el)) {
                anchor = el;
                timer = setTimeout(showHint, 280);
                break;
            }
            if (el.matches("input, textarea, [data-clay-tree-caption], td, th")) break;
        }
    }
    function leave(event) {
        if (anchor?.contains(event.target) && !anchor.contains(event.relatedTarget)) hideHint();
    }
    document.addEventListener("pointerover", inspect, true);
    document.addEventListener("pointerout", leave, true);
    document.addEventListener("focusin", inspect, true);
    document.addEventListener("focusout", leave, true);
    document.addEventListener("pointerdown", hideHint, true);
    document.addEventListener("keydown", hideHint, true);
    document.addEventListener("input", hideHint, true);
    window.addEventListener("resize", hideHint);
    window.addEventListener("scroll", hideHint, true);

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
        if (hint && (!anchor?.isConnected || textOf(anchor) !== hint.textContent)) hideHint();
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
