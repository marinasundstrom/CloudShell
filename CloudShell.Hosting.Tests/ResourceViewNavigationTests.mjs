import test from 'node:test';
import { runInNewContext } from 'node:vm';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

test('resource navigation tracks pane and link widths across resizes and reconnection', async t => {
    const source = await readFile(new URL('../CloudShell.Components/wwwroot/resourceViewNavigation.js', import.meta.url), 'utf8');
    const frames = new Set();
    let Strip, observer;
    const globals = {
        HTMLElement: class {
            isConnected = true;
            showPopover() {}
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

test('view picker stays in the viewport, focuses the active link and releases listeners', async () => {
    const source = await readFile(new URL('../CloudShell.Components/wwwroot/resourceViewNavigation.js', import.meta.url), 'utf8');
    const registry = new Map();
    const window = Object.assign(new EventTarget(), { innerWidth: 390, innerHeight: 340 });
    class Element extends EventTarget {
        isConnected = true;
        style = {};
        showPopover() { this.open = true; }
        hidePopover() { this.open = false; }
        matches() { return this.open; }
    }
    runInNewContext(source, {
        HTMLElement: Element, window, AbortController, queueMicrotask,
        getComputedStyle: () => ({ direction: 'ltr' }),
        customElements: { get: key => registry.get(key), define: (key, type) => registry.set(key, type) }
    });
    const picker = new (registry.get('cloudshell-view-picker'))();
    const trigger = new Element();
    const options = new Element();
    const active = { focus() { this.focused = true; } };
    picker.querySelector = selector => selector === 'fluent-button' ? trigger : options;
    trigger.getBoundingClientRect = () => ({ left: 250, top: 122, bottom: 154 });
    options.getBoundingClientRect = () => ({ width: 182, height: 174 });
    options.querySelector = () => active;
    picker.connectedCallback();
    await Promise.resolve();
    trigger.dispatchEvent(new Event('click'));
    assert.equal(options.open, true);
    assert.equal(active.focused, true);
    assert.equal(options.style.top, '158px');
    assert.equal(options.style.left, '200px');
    assert.equal(options.style.maxHeight, '174px');
    window.dispatchEvent(new Event('resize'));
    assert.equal(options.open, false);

    trigger.getBoundingClientRect = () => ({ left: 40, top: 290, bottom: 322 });
    trigger.dispatchEvent(new Event('click'));
    assert.equal(options.style.top, '112px');
    trigger.dispatchEvent(new Event('click'));
    assert.equal(options.open, false);
    picker.disconnectedCallback();
    trigger.dispatchEvent(new Event('click'));
    assert.equal(options.open, false);
});
