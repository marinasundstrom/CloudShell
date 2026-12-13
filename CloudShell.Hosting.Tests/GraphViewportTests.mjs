import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { runInNewContext } from 'node:vm';

const asset = name => readFile(new URL('../CloudShell.Hosting/wwwroot/' + name, import.meta.url), 'utf8');
const context = {};
runInNewContext(await asset('d3.v7.min.js'), context);
const source = await asset('graph-viewport.js');
const GraphViewport = runInNewContext(source.replace("import './d3.v7.min.js';", '')
    .replace('export class', 'class') + '\nGraphViewport', context);

function viewport(width, height) {
    const view = new GraphViewport();
    view.svg = {
        node: () => ({ viewBox: { baseVal: { width, height } } }),
        interrupt() { return this; },
        call(_, transform) { view.transform = transform; }
    };
    view.zoom = {};
    view.updateHighlights = () => {};
    return view;
}

test('fitted maps leave the lower control row clear in narrow and wide layouts', () => {
    for (const [width, height] of [[262, 407], [1232, 532]]) {
        const view = viewport(width, height);
        view.fitBounds(-800, -1200, 400, 1800);
        const t = view.transform;
        assert.ok(t.applyY(-1200) >= -height / 2);
        assert.ok(t.applyY(1800) <= height / 2 - 56);
        assert.ok(t.applyX(-800) >= -width / 2 && t.applyX(400) <= width / 2);
    }
});

test('the finder follows the refreshed node and releases selection when it disappears', () => {
    const view = viewport(320, 400);
    view.nodes = [{ id: 'api', x: 8, y: 10 }];
    view.focusNode('api');
    view.nodes = [{ id: 'api', x: -110, y: 220 }];
    view.refreshSelection(new Set(['api']));
    view.centerFocusedNode();
    assert.equal(view.transform.applyX(-110), 0);
    assert.equal(view.transform.applyY(220), 0);
    view.nodes = [];
    view.refreshSelection(new Set());
    assert.equal(view.selectedNode, null);
    assert.equal(view.autoFit, true);
});

test('card labels fit the available width and preserve identifying suffixes', () => {
    const view = new GraphViewport();
    const measure = text => Array.from(text).reduce((sum, ch) => sum + (ch === 'W' ? 12 : 6), 0);
    const fit = text => view.fitLabel(text, 96, measure);
    assert.equal(fit('Sample API'), 'Sample API');
    const labels = ['01', '02'].map(id => fit('WWWarehouseReservationService-' + id));
    assert.notEqual(labels[0], labels[1]);
    assert.ok(labels.every(label => label.includes('…') && measure(label) <= 96));
    assert.ok(labels[0].endsWith('-01'));
    const emoji = '👩‍💻';
    const result = fit(emoji.repeat(12));
    assert.equal(result.replaceAll(emoji, ''), '…');
});

test('search follows the history entry and reset clears only that entry', () => {
    context.navigation = { currentEntry: { key: 'first' } };
    const view = viewport(320, 400);
    view.nodes = [{ id: 'api', x: 8, y: 10 }];
    view.fitNodes = () => {};
    const bookmark = { search: 'service', matchId: 'api' };
    assert.equal(view.restoreSearch(), null);
    view.focusSearch(bookmark);
    context.navigation.currentEntry.key = 'second';
    assert.equal(view.restoreSearch(), null);
    view.focusSearch({ search: 'absent', matchId: null });
    context.navigation.currentEntry.key = 'first';
    assert.equal(view.restoreSearch(), bookmark);
    view.resetZoom();
    assert.equal(view.restoreSearch(), null);
    context.navigation.currentEntry.key = 'second';
    assert.equal(view.restoreSearch().search, 'absent');
    view.focusSearch({ search: '', matchId: null });
    assert.equal(view.restoreSearch(), null);
    delete context.navigation;
});

test('keyboard traversal stays within the map and leaves Tab to the browser', () => {
    const view = viewport(320, 400);
    view.nodes = [{ id: 'api' }, { id: 'database' }, { id: 'queue' }];
    assert.equal(view.keyboardTarget('Home', 2).id, 'api');
    assert.equal(view.keyboardTarget('ArrowLeft', 0).id, 'api');
    assert.equal(view.keyboardTarget('ArrowDown', 0).id, 'database');
    assert.equal(view.keyboardTarget('ArrowRight', 1).id, 'queue');
    assert.equal(view.keyboardTarget('ArrowUp', 1).id, 'api');
    assert.equal(view.keyboardTarget('End', 0).id, 'queue');
    assert.equal(view.keyboardTarget('Tab', 2), undefined);
});

test('selection follows a single tap and closes on removal, reset or a new search', () => {
    const view = viewport(320, 400);
    const calls = [];
    view.interop = { invokeMethodAsync: (_, id) => calls.push(id) };
    view.nodes = [{ id: 'a', x: 0, y: 0 }, { id: 'b', x: 0, y: 0 }];
    view.fitNodes = () => {};
    view.selectNode(view.nodes[0]);
    view.refreshSelection(new Set(['a', 'b']));
    assert.deepEqual(calls, ['a']);
    view.refreshSelection(new Set(['b']));
    view.selectNode(view.nodes[1]);
    view.resetZoom();
    view.selectNode(view.nodes[0]);
    view.focusSearch({ search: 'b', matchId: 'b' });
    assert.deepEqual(calls, ['a', null, 'b', null, 'a', null]);
    assert.equal(view.selectedNode.id, 'b');
    view.resetZoom();
});
