window.clayGridInline = {
    focusFirst(selector) {
        const target = document.querySelector(selector);
        if (!target) return false;
        const focusable = target.matches('input,button,[tabindex]')
            ? target
            : target.querySelector('input:not([type="hidden"]):not([disabled]),button:not([disabled]),[tabindex="0"]');
        if (!focusable) return false;
        focusable.focus({ preventScroll: true });
        if (focusable instanceof HTMLInputElement && focusable.type === 'text') focusable.select();
        return true;
    },

    focusNext() {
        const active = document.activeElement;
        if (!active || active.closest('button')) return false;
        const row = active.closest('tr');
        if (!row) return false;
        const items = Array.from(row.querySelectorAll('input:not([type="hidden"]):not([disabled]),button:not([disabled]),[tabindex="0"]'))
            .filter(element => element.getClientRects().length > 0 && element.getAttribute('aria-disabled') !== 'true');
        const index = items.indexOf(active);
        if (index < 0) return false;
        const next = items[(index + 1) % items.length];
        setTimeout(() => next.focus({ preventScroll: true }), 50);
        return true;
    }
};
