import './d3.v7.min.js';

// Shared by the resource and environment maps. Each supplies its own bounds and highlights.
export class GraphViewport {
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
