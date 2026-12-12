import '/_content/CloudShell.Hosting/d3.v7.min.js';

const observers = new WeakMap();

export function renderRabbitMQThroughput(element, samples) {
    if (!element) {
        return;
    }

    const d3 = globalThis.d3;
    if (!d3) {
        element.replaceChildren();
        element.textContent = 'D3 is unavailable.';
        return;
    }

    const data = (samples || [])
        .map(sample => ({
            timestamp: Number(sample.timestamp || 0),
            publish: nullableNumber(sample.publish),
            deliverGet: nullableNumber(sample.deliverGet),
            ack: nullableNumber(sample.ack)
        }))
        .filter(sample => sample.timestamp > 0)
        .sort((left, right) => left.timestamp - right.timestamp);

    drawThroughput(element, data, d3);
    ensureObserver(element, () => drawThroughput(element, data, d3));
}

export function disposeRabbitMQChart(element) {
    const observer = observers.get(element);
    if (observer) {
        observer.disconnect();
        observers.delete(element);
    }
}

function ensureObserver(element, redraw) {
    let observer = observers.get(element);
    if (observer) {
        observer.disconnect();
    }

    observer = new ResizeObserver(redraw);
    observer.observe(element);
    observers.set(element, observer);
}

function drawThroughput(element, data, d3) {
    element.replaceChildren();

    const width = element.clientWidth;
    if (!width) return;
    const compact = width < 440;
    const margin = { top: 36, right: 30, bottom: 30, left: 52 };
    const height = compact ? 210 : 270;
    const series = [
        { key: 'publish', label: 'Publish', className: 'throughput-publish' },
        { key: 'deliverGet', label: 'Deliver/Get', className: 'throughput-deliver' },
        { key: 'ack', label: 'Ack', className: 'throughput-ack' }
    ];
    const values = data.flatMap(sample => series
        .map(item => sample[item.key])
        .filter(value => value !== null));
    const maxRate = Math.max(1, d3.max(values) || 0);
    const extent = d3.extent(data, sample => sample.timestamp);
    const minTime = extent[0] ?? Date.now() - 300000;
    const maxTime = extent[1] ?? minTime;

    const svg = d3.select(element)
        .append('svg')
        .attr('viewBox', `0 0 ${width} ${height}`)
        .style('height', `${height}px`)
        .attr('role', 'img')
        .attr('aria-label', 'RabbitMQ throughput');

    const x = d3.scaleTime()
        .domain([new Date(minTime), new Date(maxTime)])
        .range([margin.left, width - margin.right]);

    const y = d3.scaleLinear()
        .domain([0, maxRate])
        .nice()
        .range([height - margin.bottom, margin.top]);

    const timeAxis = d3.axisBottom(x).tickFormat(d3.timeFormat('%H:%M:%S'));
    if (maxTime === minTime) {
        timeAxis.tickValues([new Date(minTime)]);
    } else if (compact) {
        timeAxis.tickValues([new Date(minTime), new Date(maxTime)]);
    } else {
        timeAxis.ticks(Math.min(6, Math.floor(width / 120)));
    }

    svg.append('g')
        .attr('class', 'axis')
        .attr('transform', `translate(0,${height - margin.bottom})`)
        .call(timeAxis);

    svg.append('g')
        .attr('class', 'axis')
        .attr('transform', `translate(${margin.left},0)`)
        .call(d3.axisLeft(y).ticks(5).tickFormat(value => `${d3.format('.3~s')(value)}/s`));

    const line = key => d3.line()
        .defined(sample => sample[key] !== null)
        .x(sample => x(new Date(sample.timestamp)))
        .y(sample => y(sample[key] || 0));

    for (const item of series) {
        svg.append('path')
            .datum(data)
            .attr('class', `throughput-line ${item.className}`)
            .attr('fill', 'none')
            .attr('stroke-width', 2.4)
            .attr('d', line(item.key));

        svg.append('g')
            .selectAll('circle')
            .data(data.filter(sample => sample[item.key] !== null))
            .join('circle')
            .attr('class', `throughput-point ${item.className}`)
            .attr('cx', sample => x(new Date(sample.timestamp)))
            .attr('cy', sample => y(sample[item.key] || 0))
            .attr('r', compact && data.length > 10 ? 1.6 : 2.7);
    }

    const legend = svg.append('g')
        .attr('transform', `translate(${compact ? 2 : margin.left},10)`);

    series.forEach((item, index) => appendLineLegendItem(legend, index * (compact ? (width - 50) / 2 : 104), item.className, item.label));
}

function appendLineLegendItem(legend, x, className, label) {
    const item = legend.append('g')
        .attr('transform', `translate(${x},0)`);

    item.append('line')
        .attr('class', `legend-line ${className}`)
        .attr('x1', 0)
        .attr('x2', 12)
        .attr('y1', 5)
        .attr('y2', 5);

    item.append('text')
        .attr('class', 'legend-label')
        .attr('x', 18)
        .attr('y', 9)
        .text(label);
}

function nullableNumber(value) {
    return value === null || value === undefined
        ? null
        : Math.max(Number(value), 0);
}
