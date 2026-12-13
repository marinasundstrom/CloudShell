import './d3.v7.min.js';

// Shared by the resource and environment maps. Each supplies its own bounds and highlights.
export class GraphViewport {
    constructor(interop) {
        this.interop = interop;
        this.selectionId = null;
    }

    // One tab stop per map. Arrow navigation centers even a tiny or off-screen card.
    bindKeyboard() {
        this.nodeElements.attr("role", "button")
            .attr("aria-label", node => [node.label, node.type, node.stateLabel].filter(Boolean).join(" · "))
            .on("keydown.graph", (event, node) => {
                if (event.altKey || event.ctrlKey || event.metaKey) return;
                const index = this.nodes.indexOf(node);
                const next = this.keyboardTarget(event.key, index);
                if (next) {
                    this.hoveredNode = null;
                    this.focusNode(next.id);
                    this.showSelection(next.id);
                    this.tabStop(next.id)?.focus({ preventScroll: true });
                } else if (event.key === "Escape") {
                    this.clearSelection();
                } else if (event.key === "Enter" || event.key === " ") {
                    if (!event.repeat) this.selectNode(node);
                } else return;
                event.preventDefault();
                event.stopPropagation();
            });
        this.tabStop(this.tabId);
    }

    keyboardTarget(key, index) {
        const last = this.nodes.length - 1;
        switch (key) {
            case "ArrowRight": case "ArrowDown": return this.nodes[Math.min(last, index + 1)];
            case "ArrowLeft": case "ArrowUp": return this.nodes[Math.max(0, index - 1)];
            case "Home": return this.nodes[0];
            case "End": return this.nodes[last];
        }
    }

    tabStop(id) {
        this.tabId = this.nodes.find(node => node.id === id)?.id ?? this.nodes[0]?.id;
        return this.nodeElements?.attr("tabindex", node => node.id === this.tabId ? 0 : -1)
            .filter(node => node.id === this.tabId).node();
    }

    showSelection(id) {
        if (this.selectionId === id) return;
        this.selectionId = id;
        this.interop?.invokeMethodAsync("SelectGraphNode", id);
    }

    selectNode(node) {
        this.focusedNode = null;
        this.selectedNode = this.selectionId === node.id ? null : node;
        this.tabStop(node.id);
        this.showSelection(this.selectedNode?.id ?? null);
        this.updateHighlights();
    }

    clearSelection() {
        this.focusedNode = this.selectedNode = this.hoveredNode = null;
        this.showSelection(null);
        this.updateHighlights();
        this.tabStop(this.tabId)?.focus({ preventScroll: true });
    }

    // Retain searches only in this document, scoped to a single Back/Forward entry.
    static searches = new Map();

    restoreSearch() {
        this.entry = globalThis.navigation?.currentEntry?.key;
        if (!this.entry) {
            // Older browsers only need an opaque key alongside Blazor's navigation state.
            this.entry = history.state?.cloudShellGraph;
            if (!this.entry) {
                this.entry = Math.random().toString(36);
                history.replaceState({ ...history.state, cloudShellGraph: this.entry }, "");
            }
        }
        return GraphViewport.searches.get(this.entry) ?? null;
    }

    focusSearch(bookmark) {
        this.showSelection(null);
        this.tabStop(bookmark.matchId);
        this.focusNode(bookmark.matchId);
        const searches = GraphViewport.searches;
        searches.delete(this.entry);
        if (!bookmark.search.trim()) return;
        searches.set(this.entry, bookmark);
        if (searches.size > 20) searches.delete(searches.keys().next().value);
    }

    // Keep the identifying end of names such as replicas and numbered services.
    // Measure off-screen once per text style rather than forcing SVG layout per node.
    fitLabels(selection, read, width) {
        const first = selection.node();
        if (!first) return;
        this.measurement ??= document.createElement("canvas").getContext("2d");
        const style = getComputedStyle(first);
        this.measurement.font = style.fontWeight + " " + style.fontSize + " " + style.fontFamily;
        const measure = value => this.measurement.measureText(value).width;
        selection.text(node => this.fitLabel(read(node) ?? "", width, measure));
    }

    fitLabel(value, width, measure) {
        if (measure(value) <= width) return value;
        this.segmenter ??= new Intl.Segmenter(undefined, { granularity: "grapheme" });
        const parts = Array.from(this.segmenter.segment(value), part => part.segment);
        let low = 0, high = parts.length - 1;
        let result = "…";
        while (low <= high) {
            const count = Math.floor((low + high) / 2);
            const tail = Math.floor(count / 3);
            const label = parts.slice(0, count - tail).join("") + "…" + parts.slice(parts.length - tail).join("");
            if (measure(label) <= width) {
                result = label;
                low = count + 1;
            } else {
                high = count - 1;
            }
        }
        return result;
    }

    initializeZoom() {
        this.autoFit = true;
        this.zoom = d3.zoom()
            .scaleExtent([0.05, 4])
            .on("zoom", event => {
                if (event.sourceEvent) {
                    this.autoFit = false;
                    this.focusedNode = null;
                }
                this.baseGroup.attr("transform", event.transform);
            });
        this.svg.call(this.zoom);
    }

    zoomBy(scale) {
        this.focusedNode = null;
        this.autoFit = false;
        this.svg.transition().duration(160).call(this.zoom.scaleBy, scale);
    }

    focusNode(id) {
        const node = this.nodes.find(item => item.id === id);
        if (!node) {
            this.resetZoom();
            return;
        }

        this.autoFit = false;
        this.hoveredNode = null;
        this.focusedNode = node;
        this.selectedNode = node;
        this.svg.interrupt();
        this.centerFocusedNode();
        this.updateHighlights();
    }

    resetZoom() {
        this.showSelection(null);
        GraphViewport.searches.delete(this.entry);
        this.svg.interrupt();
        this.focusedNode = null;
        this.selectedNode = null;
        this.hoveredNode = null;
        this.updateHighlights();
        this.autoFit = true;
        this.fitNodes();
    }

    centerFocusedNode() {
        const node = this.focusedNode;
        if (node) this.svg.call(this.zoom.transform, d3.zoomIdentity.translate(-node.x, -node.y));
    }

    refreshSelection(visibleIds) {
        if (this.focusedNode) {
            this.focusedNode = this.nodes.find(node => node.id === this.focusedNode.id);
            if (!this.focusedNode) this.autoFit = true;
        }
        if (this.selectionId && !visibleIds.has(this.selectionId)) this.showSelection(null);
        if (!visibleIds.has(this.selectedNode?.id)) this.selectedNode = null;
        if (!visibleIds.has(this.hoveredNode?.id)) this.hoveredNode = null;
    }

    fitBounds(minX, minY, maxX, maxY) {
        const viewport = this.svg.node()?.viewBox.baseVal;
        if (!viewport?.width || !viewport.height || maxX <= minX || maxY <= minY) return;
        // Leave the bottom row clear for the floating zoom controls.
        const controls = 56;
        const scale = Math.max(0.05, Math.min(1,
            (viewport.width - 48) / (maxX - minX),
            (viewport.height - 48 - controls) / (maxY - minY)));
        this.svg.call(this.zoom.transform, d3.zoomIdentity
            .translate(-scale * (minX + maxX) / 2, -controls / 2 - scale * (minY + maxY) / 2)
            .scale(scale));
    }
}
