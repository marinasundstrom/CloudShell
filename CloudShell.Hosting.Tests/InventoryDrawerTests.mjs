import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { runInNewContext } from 'node:vm';

test('inventory dismissal respects nested controls and the independent shell breakpoint', async () => {
    const source = await readFile(new URL('../CloudShell.Hosting/wwwroot/shell.js', import.meta.url), 'utf8');
    const events = {};
    let dismissed = 0;
    const backdrop = { click: () => dismissed++ };
    const document = {
        addEventListener: (name, callback) => events[name] = callback,
        querySelectorAll: () => [],
        querySelector: selector => selector === '.inventory-backdrop' ? backdrop : null
    };
    const viewport = { matches: true, addEventListener(_, callback) { this.change = callback; } };
    const window = {
        matchMedia: query => query === '(max-width: 760px)' ? viewport : { matches: true, addEventListener() {} }
    };
    runInNewContext(source, { window, document });
    assert.equal(window.cloudShellNav.isInventoryDrawer(), true);

    const inventory = { parentElement: document, querySelector: () => ({}) };
    const target = { closest: selector => selector === '#resource-inventory' ? inventory : null };
    events.keydown({ key: 'Escape', target });
    events.keydown({ key: 'Escape', target: { closest: () => null } });
    assert.equal(dismissed, 0);
    inventory.querySelector = () => null;
    events.keydown({ key: 'Escape', target });
    assert.equal(dismissed, 1);

    viewport.matches = false;
    viewport.change();
    assert.equal(dismissed, 2);
    assert.equal(window.cloudShellNav.isInventoryDrawer(), false);
    viewport.matches = true;
    viewport.change();
    assert.equal(dismissed, 2);
});

test('dismissing a Fluent menu leaves its render tree and trigger under component control', async () => {
    const source = await readFile(new URL('../CloudShell.Hosting/wwwroot/shell.js', import.meta.url), 'utf8');
    const events = {};
    const control = {
        remove: () => assert.fail('removed a Blazor-managed overlay'),
        removeAttribute: () => assert.fail('changed a Fluent trigger')
    };
    const document = {
        addEventListener: (name, callback) => events[name] = callback,
        querySelectorAll: selector => selector.includes('fluent-') ? [control] : []
    };
    const window = { matchMedia: () => ({ addEventListener() {} }) };
    runInNewContext(source, { window, document });
    const target = { closest: () => null };
    events.pointerdown?.({ target });
    events.focusin?.({ target });
    events.keydown({ key: 'Escape', target });
});
