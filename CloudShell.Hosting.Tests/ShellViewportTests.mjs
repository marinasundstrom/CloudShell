import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { runInNewContext } from 'node:vm';

test('shell restores desktop navigation immediately and never carries an open drawer across breakpoints', async () => {
    const source = await readFile(new URL('../CloudShell.Hosting/wwwroot/shell.js', import.meta.url), 'utf8');
    const listeners = new Set();
    const viewport = {
        matches: true,
        addEventListener: (_, listener) => listeners.add(listener),
        removeEventListener: (_, listener) => listeners.delete(listener),
        resize(compact) {
            this.matches = compact;
            for (const listener of listeners) listener();
        }
    };
    const window = { matchMedia: query => query.includes('56.25rem') ? viewport : { addEventListener() {} } };
    let collapsed;
    const main = {};
    const shell = {
        classList: {
            toggle: (_, value) => collapsed = value,
            contains: () => collapsed
        },
        querySelector: selector => selector === '.shell-main' ? main : null
    };
    const document = {
        addEventListener() {},
        querySelectorAll: selector => selector === '.shell' ? [shell] : []
    };
    // Browser storage is unavailable. Use the user's server-side preference.
    runInNewContext(source, { window, document });
    const nav = window.cloudShellNav;
    const changes = [];
    nav.observeViewport({ async invokeMethodAsync(_, compact) { changes.push(compact); } }, true);
    nav.setCollapsed(false, false);
    assert.equal(main.inert, true);
    viewport.resize(false);
    assert.equal(main.inert, false);
    assert.equal(collapsed, true);

    nav.setCollapsed(false, true);
    viewport.resize(true);
    assert.equal(collapsed, true);
    assert.equal(main.inert, false);
    viewport.resize(false);
    assert.equal(collapsed, false);
    assert.deepEqual(changes, [false, true, false]);
});

test('navigation resets both resource scroll layouts and preserves the inventory position', async () => {
    const source = await readFile(new URL('../CloudShell.Hosting/wwwroot/shell.js', import.meta.url), 'utf8');
    const panes = new Map(['.operations-main', '.operations-content', '.inventory-body', '.inventory-rows']
        .map(selector => [selector, { scrollTop: 140, scrollLeft: 8 }]));
    const document = {
        documentElement: {}, body: {},
        addEventListener() {},
        querySelectorAll: selector => selector.split(',').map(key => panes.get(key.trim())).filter(Boolean)
    };
    const window = { scrollTo() {}, matchMedia: () => ({ addEventListener() {} }) };
    runInNewContext(source, { window, document });
    window.cloudShellLayout.scrollToTop();
    for (const [selector, pane] of panes) {
        const inventory = selector.startsWith('.inventory');
        assert.equal(pane.scrollTop, inventory ? 140 : 0, selector);
        assert.equal(pane.scrollLeft, inventory ? 8 : 0, selector);
    }
});

test('a late navigation reset keeps an explicitly restored list row visible', async () => {
    const source = await readFile(new URL('../CloudShell.Hosting/wwwroot/shell.js', import.meta.url), 'utf8');
    let revealed = false;
    const document = {
        addEventListener() {},
        querySelectorAll: () => [],
        activeElement: {
            hasAttribute: name => name === 'data-restore-focus',
            scrollIntoView: options => revealed = options.block === 'nearest'
        }
    };
    const window = { matchMedia: () => ({ addEventListener() {} }) };
    runInNewContext(source, { window, document });
    window.cloudShellLayout.scrollToTop();
    assert.equal(revealed, true);
});
