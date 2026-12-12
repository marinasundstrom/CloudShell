import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

test('resource navigation tracks pane and link widths across resizes and reconnection', async t => {
    const source = await readFile(new URL('../CloudShell.Components/wwwroot/resourceViewNavigation.js', import.meta.url), 'utf8');
    const frames = new Set();
    let Strip, observer;
    const globals = {
        HTMLElement: class {
            isConnected = true;
            querySelector() { return this.links; }
            toggleAttribute(name, value) { assert.equal(name, 'compact'); this.compact = value; }
        },
        ResizeObserver: class {
            targets = [];
            constructor(callback) { observer = this; this.notify = callback; }
            observe(target) { this.targets.push(target); }
            disconnect() { this.targets = []; }
        },
        customElements: { get: () => Strip, define: (_, type) => { Strip = type; } },
        requestAnimationFrame: callback => { frames.add(callback); return callback; },
        cancelAnimationFrame: callback => frames.delete(callback)
    };
    for (const [name, value] of Object.entries(globals)) {
        const previous = Object.getOwnPropertyDescriptor(globalThis, name);
        t.after(() => previous ? Object.defineProperty(globalThis, name, previous) : delete globalThis[name]);
        globalThis[name] = value;
    }
    await import('data:text/javascript;base64,' + Buffer.from(source).toString('base64'));
    const strip = new Strip();
    strip.connectedCallback();
    const links = strip.links = {};
    await Promise.resolve();
    assert.deepEqual(observer.targets, [strip, links]);

    const resize = (target, width) => observer.notify([{ target, contentRect: { width } }]);
    const render = compact => {
        for (const frame of frames) frame();
        frames.clear();
        assert.equal(strip.compact, compact);
        assert.equal(links.inert, compact);
    };
    resize(strip, 588);
    resize(links, 1090);
    render(true);
    resize(strip, 1090);
    render(false);
    resize(links, 1090.5);
    render(true);
    resize(links, 0);
    render(true);
    resize(links, 600);
    render(false);

    resize(strip, 520);
    strip.disconnectedCallback();
    assert.equal(frames.size, 0);
    assert.deepEqual(observer.targets, []);
    strip.connectedCallback();
    await Promise.resolve();
    resize(strip, 520);
    resize(links, 600);
    render(true);
});
