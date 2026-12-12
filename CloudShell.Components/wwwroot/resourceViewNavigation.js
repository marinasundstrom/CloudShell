// Measure the actual Fluent links so provider tabs, translations and density
// changes follow the same rule as resizing the inventory or shell sidebar.
class ResourceViewStrip extends HTMLElement {
    connectedCallback() {
        // Blazor can insert the element before its children on later visits.
        queueMicrotask(() => {
            if (!this.isConnected || this.observer) return;
            const links = this.querySelector(".view-links");
            if (!links) return;
            let available, required;
            this.observer = new ResizeObserver(entries => {
                for (const entry of entries) {
                    if (entry.target === this) available = entry.contentRect.width;
                    if (entry.target === links) required = entry.contentRect.width;
                }
                // Swapping the row and menu can itself change the observed height.
                cancelAnimationFrame(this.frame);
                if (available && required) {
                    this.frame = requestAnimationFrame(() => {
                        const compact = required > available;
                        this.toggleAttribute("compact", compact);
                        links.inert = compact;
                    });
                }
            });
            this.observer.observe(this);
            this.observer.observe(links);
        });
    }

    disconnectedCallback() {
        cancelAnimationFrame(this.frame);
        this.observer?.disconnect();
        this.observer = null;
    }
}

if (typeof ResizeObserver !== "undefined" && !customElements.get("cloudshell-view-strip")) {
    customElements.define("cloudshell-view-strip", ResourceViewStrip);
}
