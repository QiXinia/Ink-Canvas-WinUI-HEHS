import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stripTypeScriptTypes } from 'node:module';
import test from 'node:test';
import { LabPresentationGrant, LAB_PRESENTATION_APPROVAL_MS, LAB_PRESENTATION_IDLE_MS } from
  '../harmony/entry/src/main/ets/pages/LabPresentationGrant.ts';
import { validLabFrame } from '../harmony/entry/src/main/ets/pages/LabBridgeProtocol.ts';
import { loadAdapter } from './node/arkts-adapter.mjs';

const file = name => new URL(`../harmony/entry/src/main/ets/pages/${name}`, import.meta.url);
const sample = JSON.parse(readFileSync(new URL('../shared/presentation/v1.json', import.meta.url), 'utf8')).example;
const frame = (seq, values = {}) => ({ ...sample, seq, ...values });

function makePanel() {
  const source = readFileSync(file('PhysicsLabPanel.ets'), 'utf8');
  const methods = ['sharingChanged', 'shareWindow', 'waitForShareFrame', 'stopSharing'].map(name => {
    const member = source.match(new RegExp(`^  private (?:async )?${name}\\([^]*?^  }`, 'm'))?.[0];
    assert.ok(member, name);
    return member;
  });
  const timers = new Map();
  let nextTimer = 0;
  let clock = 100;
  const schedule = (action, ms) => { timers.set(++nextTimer, { action, ms }); return nextTimer; };
  const clear = id => timers.delete(id);
  const systemDateTime = { getUptime: () => clock * 1e6, TimeType: { STARTUP: 0 } };
  const Panel = new Function('LabPresentationGrant', 'LAB_PRESENTATION_APPROVAL_MS', 'LAB_PRESENTATION_IDLE_MS',
    'systemDateTime', 'setTimeout', 'clearTimeout', `return ${stripTypeScriptTypes(`class Panel {\n${methods.join('\n')}\n}`)}`)(
      LabPresentationGrant, LAB_PRESENTATION_APPROVAL_MS, LAB_PRESENTATION_IDLE_MS, systemDateTime, schedule, clear);
  const events = [];
  const panel = Object.assign(new Panel(), {
    shareGrant: null, sharing: false, shareTimer: -1, lastSharedSeq: 0,
    cloudShare: true, lanShare: true, visible: true, inBackground: false,
    sources: ['camera', 'light'], captureSources: ['camera'], frameFits: validLabFrame,
    send: json => events.push(JSON.parse(json)), onShare: async () => true,
    onStopShare: grant => events.push({ stopped: grant.id }),
    onShareFrame: (grant, frame) => events.push({ grant: grant.id, frame })
  });
  return { panel, events, timers, advance: ms => { clock += ms; } };
}

for (const target of ['lab', 'cloud']) {
  test(`${target} grants bind the chart title and live scope without pinning the heat-map row`, async () => {
    const { panel, events, advance } = makePanel();
    const first = frame(10, { running: false });
    await panel.sharingChanged({ target, enabled: true, frame: first });
    const grant = panel.shareGrant;
    advance(500);
    const heatmap = frame(11, { running: false, channels: first.channels.map(channel => ({ ...channel, name: 'y = 2' })) });
    panel.shareWindow(heatmap);
    panel.shareWindow(frame(10, { title: 'Old experiment', running: true }));
    assert.equal(grant.valid, true);
    panel.shareWindow(frame(12, { running: true }));
    assert.equal(grant.valid, false);
    assert.deepEqual(events, [{ type: 'sharing', enabled: true }, { grant: grant.id, frame: heatmap },
      { stopped: grant.id }, { type: 'sharing', enabled: false }]);

    await panel.sharingChanged({ target, enabled: true, frame: frame(20, { running: true }) });
    const live = panel.shareGrant;
    panel.shareWindow(frame(21, { running: false, title: 'Different chart' }));
    assert.equal(live.valid, false);
  });
}

test('expired and superseded approval callbacks leave the newer grant intact', async () => {
  const { panel, events, timers, advance } = makePanel();
  const oldApproval = Promise.withResolvers();
  panel.onShare = grant => grant.target === 'lab' ? oldApproval.promise : Promise.resolve(true);
  const oldStart = panel.sharingChanged({ target: 'lab', enabled: true, frame: frame(8) });
  const old = panel.shareGrant;
  const timer = [...timers.values()].at(0);
  assert.equal(timer.ms, LAB_PRESENTATION_APPROVAL_MS);
  timer.action();
  assert.equal(old.valid, false);
  await panel.sharingChanged({ target: 'cloud', enabled: true, frame: frame(9) });
  const current = panel.shareGrant;
  oldApproval.resolve(true);
  await oldStart;
  assert.equal(panel.shareGrant, current);
  assert.equal(current.valid, true);
  assert.deepEqual(events.filter(event => event.stopped), [{ stopped: old.id }]);

  advance(4000);
  const idle = [...timers.values()].at(0);
  assert.equal(idle.ms, LAB_PRESENTATION_IDLE_MS);
  panel.shareWindow(frame(10));
  assert.notEqual([...timers.values()].at(0), idle);
  [...timers.values()].at(0).action();
  assert.equal(current.valid, false);
});

test('a fresh frame for a graph with a removed hardware source revokes consent even inside the throttle window', async () => {
  const { panel, events } = makePanel();
  await panel.sharingChanged({ target: 'lab', enabled: true, frame: frame(1) });
  const grant = panel.shareGrant;
  panel.sources = ['light'];
  panel.shareWindow(frame(2));
  assert.equal(grant.valid, false);
  assert.equal(events.some(event => event.frame), false);
});

test('LAN sends only authorized frames to the bound transport and old links cannot clear a new link', () => {
  const source = readFileSync(file('InkCastPanel.ets'), 'utf8');
  const link = source.match(/^export class InkCastLabLink \{[^]*?^}/m)?.[0].replace('export ', '');
  const Link = new Function(`return ${stripTypeScriptTypes(link)}`)();
  const first = frame(2, { running: false });
  const old = new LabPresentationGrant('lab', first);
  const next = new LabPresentationGrant('lab', first);
  const links = [new Link(old), new Link(next)];
  const sent = [];
  links.forEach((link, index) => link.bind(chart => sent.push([index, chart.seq])));
  links[0].present(first);
  links[0].present(frame(3, { running: true }));
  old.revoke();
  links[0].bind(null);
  links[0].present(frame(4, { running: false }));
  links[1].present(first);
  links[1].present(first);
  assert.deepEqual(sent, [[0, 2], [1, 2]]);
});

test('a cloud transport scope rejects a different chart before uploading and retires only its local server ID', async t => {
  const trace = [];
  const closed = Promise.withResolvers();
  globalThis.harmonyLabShareFixture = class {
    async authenticate() { trace.push('login'); }
    async createPresentation(kind, title) { trace.push([kind, title]); return { id: 'owned' }; }
    async pushPresentationFrame(id, seq) { trace.push(['send', id, seq]); }
    cancelRequest() { trace.push('cancel'); }
    async stopPresentation(id) { trace.push(['stop', id]); }
    close() { closed.resolve(); }
  };
  t.after(() => delete globalThis.harmonyLabShareFixture);
  const { CloudLabPresentation } = await loadAdapter(file('CloudLabPresentation.ets'), {
    '@inkcanvas/platform': 'export const BoardCloud = globalThis.harmonyLabShareFixture;'
  });
  const first = frame(5, { running: false });
  const adapter = new CloudLabPresentation();
  assert.equal(await adapter.start('https://school.invalid', '', '', first), true);
  adapter.present(frame(6, { title: 'Different chart' }));
  await closed.promise;
  assert.deepEqual(trace, ['login', ['lab', first.title], ['send', 'owned', 5], 'cancel', ['stop', 'owned']]);
});
