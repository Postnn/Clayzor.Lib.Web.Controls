window.clayDensity = {
    apply(value) {
        document.documentElement.dataset.density = value === "compact" ? "compact" : "comfortable";
    }
};
