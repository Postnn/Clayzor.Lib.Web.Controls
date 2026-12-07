window.clayDensity = {
    apply(value) {
        document.documentElement.dataset.density = value === "compact" || value === "extra-compact" ? value : "comfortable";
    }
};
