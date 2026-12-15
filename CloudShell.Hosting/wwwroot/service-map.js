import './d3.v7.min.js';

// Own interactions only: Blazor retains the node, edge and telemetry markup.
export function createServiceMap(element) {
    const positions = new Map();
    let svg, stage, canvas, zoom, simulation, resizeObserver;
    let structure = "";
    let manual = false;
    let matchId = null, followMatch = false;

    function useManualView() {
        manual = true;
        followMatch = false;
    }
    let vertical = false;
    let hoveredId = null, focusedId = null;
    const handlers = [];

    const labelWidths = new WeakMap();

    function placeRate(label, x1, y1, x2, y2, occupied) {
        if (!label) return;
        let size = labelWidths.get(label);
        if (!size || size.text !== label.textContent) {
            size = { text: label.textContent, halfWidth: label.getComputedTextLength() / 2 + 4 };
            labelWidths.set(label, size);
        }

        // Try the midpoint first, then move along or beside the connection.
        const midX = (x1 + x2) / 2, midY = (y1 + y2) / 2;
        for (const [offset, lift] of [[0, -6], [-.2, -6], [.2, -6], [0, 17], [0, -41], [0, 48]]) {
            const x = midX + offset * (x2 - x1), y = midY + offset * (y2 - y1) + lift;
            if (occupied.some(box => Math.abs(x - box.x) < size.halfWidth + box.halfWidth &&
                Math.abs(y - 4 - box.y) < 9 + box.halfHeight)) continue;

            occupied.push({ x, y: y - 4, halfWidth: size.halfWidth, halfHeight: 9 });
            label.setAttribute('x', x);
            label.setAttribute('y', y);
            label.removeAttribute('visibility');
            return;
        }
        // The edge title and dependencies list retain the full metrics.
        label.setAttribute('visibility', 'hidden');
    }

    function links() {
        if (!stage) return;
        const occupied = Array.from(positions.values(), ({ x, y }) => ({ x, y, halfWidth: 102, halfHeight: 34 }));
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
            placeRate(this.querySelector('.dependency-map-rate'), x1, y1, x2, y2, occupied);
        });
    }

    function highlight() {
        if (!stage) return;
        const selected = focusedId || hoveredId || matchId;
        const related = new Set(selected ? [selected] : []);
        stage.selectAll('.dependency-map-svg-edge').each(function () {
            const connected = !selected || this.dataset.source === selected || this.dataset.target === selected;
            d3.select(this).classed('is-muted', !connected);
            if (selected && connected) { related.add(this.dataset.source); related.add(this.dataset.target); }
        });
        stage.selectAll('[data-node-id]').classed('selected', function () {
            return this.dataset.nodeId === matchId;
        }).classed('is-muted', function () {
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

    function frameMatch(node, box) {
        const adjacent = [node];
        stage.selectAll('.dependency-map-svg-edge').each(function () {
            const { source, target } = this.dataset;
            if (source === node.id) adjacent.push(positions.get(target));
            if (target === node.id) adjacent.push(positions.get(source));
        });
        // Keep cards readable. Shift the center just enough to include direct peers when they fit.
        function offset(axis, size, padding) {
            const values = adjacent.map(peer => peer[axis]);
            const min = padding - Math.min(...values);
            const max = size - padding - Math.max(...values);
            const centered = size / 2 - node[axis];
            return min > max ? centered : Math.min(max, Math.max(min, centered));
        }
        svg.call(zoom.transform, d3.zoomIdentity.translate(offset('x', box.width, 110), offset('y', box.height, 44)));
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
                if (event.sourceEvent) useManualView();
                stage.attr('transform', event.transform);
            });
            svg.call(zoom);
            if (previousTransform) svg.call(zoom.transform, previousTransform);
            resizeObserver = new ResizeObserver(() => update(canvas));
            resizeObserver.observe(canvas);
            const container = canvas.closest('.dependency-map-canvas');
            for (const [selector, action] of [
                ['.service-map-zoom-in', () => { useManualView(); svg.call(zoom.scaleBy, 1.35); }],
                ['.service-map-zoom-out', () => { useManualView(); svg.call(zoom.scaleBy, 1 / 1.35); }],
                ['.service-map-reset', () => { manual = false; positions.clear(); simulation?.stop(); simulation = null; update(canvas); }]
            ]) {
                const button = container?.querySelector(selector);
                if (button) { button.addEventListener('click', action); handlers.push([button, action]); }
            }
        }
        const match = canvas.dataset.matchId || null;
        if (match !== matchId) {
            matchId = match;
            followMatch = !!match;
            manual = false;
            hoveredId = null;
            focusedId = null;
            const sidebar = canvas.closest('.dependency-map-layout')?.querySelector('.dependency-map-sidebar');
            if (sidebar) sidebar.scrollTop = 0;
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
                        event.sourceEvent.stopPropagation(); useManualView();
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
        // Keep short paths legible on phones. Branching graphs still need the force layout.
        const nodes = [...visible].map(id => positions.get(id));
        const box = canvas.viewBox.baseVal;
        const stack = box.width < 560 && nodes.length <= 4 && edges.length === nodes.length - 1 &&
            nodes.slice(1).every((node, i) => edges.some(edge =>
                edge.source === nodes[i].id && edge.target === node.id));
        if (!simulation || signature !== structure || (!manual && stack !== vertical)) {
            simulation?.stop();
            structure = signature;
            vertical = stack;
            if (vertical) {
                nodes.forEach((node, i) => {
                    node.x = box.width / 2;
                    node.y = 52 + i * 120;
                    node.vx = node.vy = 0;
                });
            } else if (!manual) {
                stage.selectAll('[data-node-id]').each(function () {
                    const node = positions.get(this.dataset.nodeId);
                    node.x = Number(this.dataset.x);
                    node.y = Number(this.dataset.y);
                    node.vx = node.vy = 0;
                });
            }
            simulation = d3.forceSimulation(nodes)
                .force('link', d3.forceLink(edges).id(node => node.id).distance(vertical ? 120 : 380).strength(.9))
                .force('charge', d3.forceManyBody().strength(vertical ? 0 : -920))
                .force('collide', d3.forceCollide(vertical ? 54 : 125).iterations(8))
                .force('x', d3.forceX(box.width / 2).strength(vertical ? .55 : .18))
                .force('y', d3.forceY(box.height / 2).strength(vertical ? .04 : .28))
                .on('tick', tick).stop();
            for (let i = 0; i < 220; i++) simulation.tick();
        }
        if (focusedId && !visible.has(focusedId)) focusedId = null;
        if (hoveredId && !visible.has(hoveredId)) hoveredId = null;
        tick();
        highlight();
        const matchNode = followMatch && positions.get(matchId);
        if (matchNode) {
            frameMatch(matchNode, box);
        } else if (!manual) fit();
    }
    update(element);
    return { update, dispose: detach };
}
