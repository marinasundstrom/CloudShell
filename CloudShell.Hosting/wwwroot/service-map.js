import './d3.v7.min.js';

// Own interactions only: Blazor retains the node, edge and telemetry markup.
export function createServiceMap(element) {
    const positions = new Map();
    let svg, stage, canvas, zoom, simulation, resizeObserver;
    let structure = "";
    let manual = false;
    let hoveredId = null, focusedId = null;
    const handlers = [];

    function links() {
        if (!stage) return;
        stage.selectAll('.dependency-map-svg-edge').each(function () {
            const source = positions.get(this.dataset.source);
            const target = positions.get(this.dataset.target);
            if (!source || !target) return;
            const dx = target.x - source.x, dy = target.y - source.y;
            const length = Math.max(Math.hypot(dx, dy), 1);
            const ux = dx / length, uy = dy / length;
            const boundary = Math.min(length / 2, 104 / Math.max(Math.abs(ux), .0001), 36 / Math.max(Math.abs(uy), .0001));
            const x1 = source.x + ux * boundary, y1 = source.y + uy * boundary;
            const x2 = target.x - ux * boundary, y2 = target.y - uy * boundary;
            const edge = d3.select(this);
            edge.select('line').attr('x1', x1).attr('y1', y1).attr('x2', x2).attr('y2', y2);
            edge.select('.dependency-map-rate').attr('x', (x1 + x2) / 2).attr('y', (y1 + y2) / 2 - 9);

        });
    }

    function highlight() {
        if (!stage) return;
        const selected = focusedId || hoveredId;
        const related = new Set(selected ? [selected] : []);
        stage.selectAll('.dependency-map-svg-edge').each(function () {
            const connected = !selected || this.dataset.source === selected || this.dataset.target === selected;
            d3.select(this).classed('is-muted', !connected);
            if (selected && connected) { related.add(this.dataset.source); related.add(this.dataset.target); }
        });
        stage.selectAll('[data-node-id]').classed('is-muted', function () {
            return !!selected && !related.has(this.dataset.nodeId);
        });
    }

    function eventNode(event) {
        return event.target.closest?.('[data-node-id]') || event.target.closest?.('a')?.querySelector('[data-node-id]');
    }

    function fit() {
        if (!canvas || !positions.size) return;
        const box = canvas.viewBox.baseVal;
        const nodes = [...positions.values()];
        const minX = Math.min(...nodes.map(n => n.x)) - 120;
        const minY = Math.min(...nodes.map(n => n.y)) - 52;
        const maxX = Math.max(...nodes.map(n => n.x)) + 120;
        const maxY = Math.max(...nodes.map(n => n.y)) + 52;
        const scale = Math.min(1, box.width / (maxX - minX), box.height / (maxY - minY));
        svg.call(zoom.transform, d3.zoomIdentity.translate(box.width / 2, box.height / 2)
            .scale(scale).translate(-(minX + maxX) / 2, -(minY + maxY) / 2));
    }

    function tick() {
        stage.selectAll('[data-node-id]').attr('transform', function () {
            const node = positions.get(this.dataset.nodeId);
            return `translate(${node.x},${node.y})`;
        });
        links();
    }

    function detach() {
        simulation?.stop();
        resizeObserver?.disconnect();
        handlers.splice(0).forEach(([button, handler]) => button.removeEventListener('click', handler));
        if (svg) svg.on('.zoom', null);
        if (stage) { stage.on('.highlight', null); stage.selectAll('[data-node-id]').on('.drag', null); }
    }

    function update(next) {
        if (!next?.isConnected) return;
        if (canvas !== next) {
            const previousTransform = canvas && manual ? d3.zoomTransform(canvas) : null;
            detach();
            canvas = next;
            svg = d3.select(canvas);
            stage = svg.select('.service-map-stage');
            stage.on('mouseover.highlight', event => { hoveredId = eventNode(event)?.dataset.nodeId; highlight(); })
                .on('mouseleave.highlight', () => { hoveredId = null; highlight(); })
                .on('focusin.highlight', event => { focusedId = eventNode(event)?.dataset.nodeId; highlight(); })
                .on('focusout.highlight', () => { focusedId = null; highlight(); });
            zoom = d3.zoom().scaleExtent([.1, 4]).on('zoom', event => {
                if (event.sourceEvent) manual = true;
                stage.attr('transform', event.transform);
            });
            svg.call(zoom);
            if (previousTransform) svg.call(zoom.transform, previousTransform);
            resizeObserver = new ResizeObserver(() => update(canvas));
            resizeObserver.observe(canvas);
            const container = canvas.closest('.dependency-map-canvas');
            for (const [selector, action] of [
                ['.service-map-zoom-in', () => { manual = true; svg.call(zoom.scaleBy, 1.35); }],
                ['.service-map-zoom-out', () => { manual = true; svg.call(zoom.scaleBy, 1 / 1.35); }],
                ['.service-map-reset', () => { manual = false; positions.clear(); simulation?.stop(); simulation = null; update(canvas); }]
            ]) {
                const button = container?.querySelector(selector);
                if (button) { button.addEventListener('click', action); handlers.push([button, action]); }
            }
        }
        const bounds = canvas.getBoundingClientRect();
        canvas.setAttribute('viewBox', `0 0 ${Math.max(bounds.width, 1)} ${Math.max(bounds.height, 1)}`);
        const visible = new Set();
        stage.selectAll('[data-node-id]').each(function () {
            const id = this.dataset.nodeId;
            visible.add(id);
            if (!positions.has(id))
                positions.set(id, { id, x: Number(this.dataset.x), y: Number(this.dataset.y) });
            const position = positions.get(id);
            d3.select(this).attr('transform', `translate(${position.x},${position.y})`)
                .call(d3.drag().container(stage.node()).subject(() => position)
                    .on('start', event => {
                        event.sourceEvent.stopPropagation(); manual = true;
                        if (!event.active) simulation.alphaTarget(.15).restart();
                        position.fx = position.x; position.fy = position.y;
                    })
                    .on('drag', event => { position.fx = event.x; position.fy = event.y; })
                    .on('end', event => {
                        if (!event.active) simulation.alphaTarget(0);
                        position.fx = null; position.fy = null;
                    }));
        });
        for (const id of positions.keys()) if (!visible.has(id)) positions.delete(id);
        const edges = stage.selectAll('.dependency-map-svg-edge').nodes()
            .map(edge => ({ source: edge.dataset.source, target: edge.dataset.target }));
        const signature = JSON.stringify([[...visible], edges]);
        if (!simulation || signature !== structure) {
            simulation?.stop();
            structure = signature;
            const box = canvas.viewBox.baseVal;
            simulation = d3.forceSimulation([...positions.values()])
                .force('link', d3.forceLink(edges).id(node => node.id).distance(270).strength(.9))
                .force('charge', d3.forceManyBody().strength(-920))
                .force('collide', d3.forceCollide(125).iterations(8))
                .force('x', d3.forceX(box.width / 2).strength(.18))
                .force('y', d3.forceY(box.height / 2).strength(.28))
                .on('tick', tick).stop();
            for (let i = 0; i < 220; i++) simulation.tick();
        }
        if (focusedId && !visible.has(focusedId)) focusedId = null;
        if (hoveredId && !visible.has(hoveredId)) hoveredId = null;
        tick();
        highlight();
        if (!manual) fit();
    }
    update(element);
    return { update, dispose: detach };
}
