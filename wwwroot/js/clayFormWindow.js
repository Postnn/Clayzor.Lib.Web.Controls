window.clayFormWindow = {
    storagePrefix: 'clayFormWindow:',
    refreshId: null,
    previousRefresh: null,
    refreshTargets: new Map(),
    childRefreshTargets: new WeakMap(),

    registerRefresh(registrationId, dotnetRef, ...context) {
        if (this.refreshTargets.size === 0) this.previousRefresh = window.refresh;
        const refresh = () => dotnetRef.invokeMethodAsync('RefreshFromChildAsync', ...context);
        this.refreshTargets.delete(registrationId);
        this.refreshTargets.set(registrationId, refresh);
        this.refreshId = registrationId;
        window.refresh = refresh;
    },

    unregisterRefresh(registrationId) {
        if (!this.refreshTargets.delete(registrationId) || this.refreshId !== registrationId) return;
        this.refreshId = Array.from(this.refreshTargets.keys()).at(-1) ?? null;
        if (this.refreshId !== null) window.refresh = this.refreshTargets.get(this.refreshId);
        else {
            if (this.previousRefresh) window.refresh = this.previousRefresh;
            else delete window.refresh;
            this.previousRefresh = null;
        }
    },

    async refreshOpenedChild(child, expectedRegistrationId = null) {
        const target = this.childRefreshTargets.get(child);
        if (!target) return expectedRegistrationId === null ? null : false;
        if ((expectedRegistrationId !== null && target.id !== expectedRegistrationId) ||
            target.refresh === undefined || this.refreshTargets.get(target.id) !== target.refresh) return false;
        return (await target.refresh()) !== false;
    },

    readSaved(formKey) {
        try {
            const value = localStorage.getItem(this.storagePrefix + formKey);
            return value ? JSON.parse(value) : null;
        } catch (_) {
            return null;
        }
    },

    open(url, formKey, defaults, refreshRegistrationId) {
        return this.openHandle(url, formKey, defaults, formKey, refreshRegistrationId) !== null;
    },

    openHandle(url, formKey, defaults, windowName = formKey, refreshRegistrationId = this.refreshId) {
        const saved = this.readSaved(formKey);
        const options = { ...defaults, ...(saved || {}) };
        const features = [
            `width=${options.width}`,
            `height=${options.height}`,
            `left=${options.left}`,
            `top=${options.top}`,
            `resizable=${options.resizable ? 'yes' : 'no'}`,
            'scrollbars=yes'
        ].join(',');
        // The child's address outlives the opener's JavaScript registry on reload.
        // Never send the marker to another application's origin.
        if (refreshRegistrationId != null) {
            const target = new URL(url, window.document?.baseURI ?? window.location.href);
            if (target.origin === window.location.origin) {
                target.searchParams.set("_clayParentRefresh", refreshRegistrationId);
                url = target.href;
            }
        }
        const child = window.open(url, windowName, features);
        if (!child) return null;
        if (refreshRegistrationId != null)
            this.childRefreshTargets.set(child, {
                id: refreshRegistrationId,
                refresh: this.refreshTargets.get(refreshRegistrationId)
            });
        else
            this.childRefreshTargets.delete(child);

        const save = () => {
            try {
                if (child.closed || child.location.origin !== window.location.origin) return;
                const current = {
                    width: child.outerWidth,
                    height: child.outerHeight,
                    left: child.screenX,
                    top: child.screenY,
                    resizable: options.resizable
                };
                localStorage.setItem(this.storagePrefix + formKey, JSON.stringify(current));
            } catch (_) {
                // Внешняя форма другого origin может запретить доступ к свойствам окна.
            }
        };
        const timer = window.setInterval(() => {
            if (child.closed) {
                window.clearInterval(timer);
                return;
            }
            save();
        }, 500);
        try {
            child.addEventListener('beforeunload', save);
        } catch (_) {
            // Browser isolation can prevent access to an external window.
        }
        return child;
    }
};

window.clayOpen = function (url, target, defaults) {
    const targetUrl = new URL(url, window.location.href);
    const formKey = target && !target.startsWith('_')
        ? target
        : 'entity:' + targetUrl.pathname.replace(/[^a-zA-Z0-9]+/g, '-').replace(/^-|-$/g, '').toLowerCase();
    const options = Object.assign({ width: 1100, height: 700, left: 50, top: 50, resizable: true }, defaults || {});
    return window.clayFormWindow.open(targetUrl.toString(), formKey, options);
};

// V4 передаёт результат как POST с JSON, закодированным функцией escape().
window.clayDialogResult = {
    async finish(callback, control, key, multiple, value) {
        const owner = window.opener;
        if (!callback) {
            if (owner?.closed) return false;
            if (owner) owner.focus();
            window.close();
            return true;
        }
        if (owner?.closed) return false;
        const form = document.createElement("form");
        form.method = "post";
        form.action = callback;
        const fields = {
            control, escaped: "1", multiReturn: multiple ? "2" : "1",
            value: value === 0 ? "0" : escape(JSON.stringify(value))
        };
        if (key) fields.callbackkey = key;
        for (const [name, content] of Object.entries(fields)) {
            const input = document.createElement("input");
            input.type = "hidden";
            input.name = name;
            input.value = content;
            form.appendChild(input);
        }
        if (key && new URL(callback).origin === window.location.origin) {
            try {
                const response = await fetch(callback, {
                    method: "POST", body: new URLSearchParams(new FormData(form)), credentials: "same-origin",
                    headers: { "X-Clay-Confirm": "1" }
                });
                if (!response.ok || response.redirected) return false;
            } catch {
                return false;
            }
            if (owner && !owner.closed) owner.focus();
            window.close();
            return true;
        }
        document.body.appendChild(form);
        form.submit();
        return true;
    },

    open(url, key, receiver) {
        const child = window.clayFormWindow.openHandle(url, "employee-search",
            { width: 1100, height: 700, resizable: true }, "users-" + key);
        if (!child) return false;
        const timer = setInterval(() => {
            if (!child.closed) return;
            clearInterval(timer);
            receiver.invokeMethodAsync("Closed", key).catch(() => {});
        }, 500);
        return true;
    },

    focus(field) {
        document.querySelector('[data-clay-field="' + CSS.escape(field) + '"] input:not([type=hidden]),' +
            '[data-clay-field="' + CSS.escape(field) + '"] textarea')?.focus();
    }
};
