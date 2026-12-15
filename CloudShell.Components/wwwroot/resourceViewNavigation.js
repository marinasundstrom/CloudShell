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

if (typeof ResizeObserver !== "undefined" && "showPopover" in HTMLElement.prototype &&
    !customElements.get("cloudshell-view-strip")) {
    customElements.define("cloudshell-view-strip", ResourceViewStrip);
}

// Keep the links in the navigation landmark, using the browser's top layer
// for clipping, outside dismissal and Escape. No menu service is required.
class ResourceViewPicker extends HTMLElement {
    connectedCallback() {
        queueMicrotask(() => {
            if (!this.isConnected || this.listeners) return;
            const button = this.querySelector("fluent-button");
            const options = this.querySelector("[popover]");
            if (!button || !options) return;

            this.listeners = new AbortController();
            const { signal } = this.listeners;
            const close = () => options.hidePopover();
            button.addEventListener("click", () => {
                if (options.matches(":popover-open")) return close();
                const anchor = button.getBoundingClientRect();
                const above = anchor.top;
                const below = window.innerHeight - anchor.bottom;
                options.style.maxHeight = Math.max(0, Math.max(above, below) - 12) + "px";
                options.showPopover({ source: button });
                const box = options.getBoundingClientRect();
                const left = getComputedStyle(this).direction === "rtl" ? anchor.right - box.width : anchor.left;
                options.style.left = Math.max(8, Math.min(left, window.innerWidth - box.width - 8)) + "px";
                options.style.top = (below >= above ? anchor.bottom + 4 : anchor.top - box.height - 4) + "px";
                (options.querySelector('[aria-current="page"]') ?? options.firstElementChild)?.focus();
            }, { signal });
            options.addEventListener("toggle", () => {
                button.setAttribute("aria-expanded", String(options.matches(":popover-open")));
            }, { signal });
            options.addEventListener("click", event => {
                if (event.target.closest("fluent-anchor")) close();
            }, { signal });
            options.addEventListener("keydown", event => {
                const links = Array.from(options.querySelectorAll("fluent-anchor"));
                const index = links.indexOf(event.target);
                if (index < 0) return;
                const targets = {
                    ArrowDown: (index + 1) % links.length,
                    ArrowUp: (index + links.length - 1) % links.length,
                    Home: 0, End: links.length - 1
                };
                if (!Object.hasOwn(targets, event.key)) return;
                event.preventDefault();
                links[targets[event.key]].focus();
            }, { signal });
            this.addEventListener("focusout", event => {
                if (event.relatedTarget && !this.contains(event.relatedTarget)) close();
            }, { signal });
            window.addEventListener("resize", close, { signal });
        });
    }

    disconnectedCallback() {
        this.listeners?.abort();
        this.listeners = null;
    }
}

if (!customElements.get("cloudshell-view-picker")) {
    customElements.define("cloudshell-view-picker", ResourceViewPicker);
}
