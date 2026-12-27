import assert from 'node:assert/strict';
import test from 'node:test';
import { InkCastFrames, InkCastPageFrames, inkCastGreeting, parseInkCastInvitation }
  from '../harmony/entry/src/main/ets/pages/InkCastWire.ts';
import { InkCastForeground, InkCastPageChannel } from '../harmony/entry/src/main/ets/pages/InkCastPages.ts';

const check = '{"Version":2,"Type":"check","Number":"003141"}\n';
const ready = '{"Version":2,"Type":"ready"}\n';
const ticket = mode => ['INKCAST2', mode, '192.168.1.7', '51230', '120001', 'a'.repeat(32), 's'.repeat(256)].join('|');
const query = step => JSON.stringify({ Version: 2, Type: 'page', Step: step }) + '\n';
const status = (index = 2, count = 3, busy = false) =>
  JSON.stringify({ Version: 2, Type: 'pages', Index: index, Count: count, Busy: busy }) + '\n';

test('Page tickets preserve the exclusive mode and cannot start an ink upload', () => {
  for (const mode of ['push', 'pull', 'pages']) {
    const peer = parseInkCastInvitation(ticket(mode), 1);
    assert.equal(peer.sends, mode === 'push');
    assert.equal(peer.pages, mode === 'pages');
    assert.equal(JSON.parse(inkCastGreeting(peer)).Mode, mode);
    if (peer.pages) assert.throws(() => inkCastGreeting({ ...peer, sends: true }));
  }
  for (const bad of ['page', 'Pages', 'pages ', 'pages|push']) {
    assert.throws(() => parseInkCastInvitation(ticket(bad), 1));
  }
  assert.throws(() => parseInkCastInvitation(ticket('pages'), 120001));
  assert.throws(() => new InkCastFrames('').accept(check + ready + status()));
});

test('Fragmented page handshakes require approval and exactly one reply per request', () => {
  for (const width of [1, 2, 9, 22, 1024]) {
    const frames = new InkCastPageFrames();
    const receive = message => {
      let response = '';
      for (let offset = 0; offset < message.length; offset += width) {
        response += frames.accept(message.slice(offset, offset + width));
      }
      return response;
    };
    assert.throws(() => frames.request(0));
    assert.equal(receive(check + ready), query(0));
    assert.equal(frames.number, '003141');
    assert.equal(frames.state, null);
    assert.equal(frames.waiting, true);
    assert.throws(() => frames.request(1));
    assert.equal(receive(status()), '');
    assert.deepEqual(frames.state, { index: 2, count: 3, busy: false });
    assert.equal(frames.waiting, false);
    assert.equal(frames.request(-1), query(-1));
    assert.throws(() => frames.request(0));
    assert.equal(receive(status(1)), '');
    assert.throws(() => frames.request(-1));
    assert.equal(frames.request(1), query(1));
    receive(status(1, 3, true));
    assert.throws(() => frames.request(1));
    assert.equal(frames.request(0), query(0));
    receive(status(3));
    assert.throws(() => frames.request(1));
    for (const step of [-2, 2, 1.5, NaN, null, '0', true]) assert.throws(() => frames.request(step));
    assert.throws(() => frames.accept(status()));
  }
});

test('Only canonical page states are accepted after the first query', () => {
  for (const invalid of [ready, check + check, check + ready + status(), check.replace('003141', '3141'),
    'x'.repeat(129), check + '\u0080', check + ' '.repeat(257)]) {
    assert.throws(() => new InkCastPageFrames().accept(invalid));
  }
  for (const invalid of [
    status(0), status(-1), status(4), status(1, 0), status(2, 2147483648), status(1, 1, 1),
    status('1'), status(1, 1, 'false'), status(2.5), status().replace('2,"Count"', '02,"Count"'),
    status().replace('2,"Count"', '2,"Index":1,"Count"'), status().replace('}', ',"Path":"x"}'),
    status().replace('\n', '\r\n'), status().replace('"pages"', '"page"'), status() + status(),
    status() + '{', 'a'.repeat(129), ready, check, '{"Version":1,"Action":"ink.insert","Strokes":[]}\n'
  ]) {
    const frames = new InkCastPageFrames();
    frames.accept(check + ready);
    assert.throws(() => frames.accept(invalid));
  }
});

function approved(t) {
  t.mock.timers.enable({ apis: ['setTimeout'] });
  const writes = [];
  const updates = [];
  let ended = 0;
  const link = new InkCastPageChannel(line => writes.push(line), (state, enabled) => {
    updates.push([state.index, state.count, state.busy, enabled]);
  }, () => ended++);
  const tick = ms => t.mock.timers.tick(ms);
  link.move(1);
  link.accept(check);
  assert.equal(link.approved, false);
  assert.equal(link.number, '003141');
  assert.deepEqual(writes, []);
  link.accept(ready);
  assert.equal(link.approved, true);
  assert.deepEqual(writes, [query(0)]);
  return { link, writes, updates, tick, ended: () => ended };
}

test('Page taps respect a 250 ms gate, busy reports, a single in-flight move and the 12 s refresh', t => {
  const { link, writes, updates, tick, ended } = approved(t);
  link.accept(status());
  assert.deepEqual(updates.at(-1), [2, 3, false, false]);
  tick(249);
  link.move(1);
  assert.equal(writes.length, 1);
  tick(1);
  assert.deepEqual(updates.at(-1), [2, 3, false, true]);
  link.move(1);
  tick(300);
  link.move(1);
  link.move(-1);
  assert.deepEqual(writes, [query(0), query(1)]);
  link.accept(status(2, 3, true));
  link.move(1);
  tick(11999);
  assert.equal(writes.length, 2);
  tick(1);
  assert.equal(writes.at(-1), query(0));
  link.accept(status());
  tick(250);
  link.move(-1);
  assert.equal(writes.at(-1), query(-1));
  tick(8000);
  assert.equal(ended(), 1);
  link.move(-1);
  link.accept(status(1));
  tick(1800000);
  assert.equal(ended(), 1);
  assert.equal(writes.length, 4);
});

test('Foreground ownership disconnects once and never resumes an old socket on return', t => {
  const { link, writes, updates, tick, ended } = approved(t);
  const host = new InkCastForeground();
  let stopped = 0;
  const close = () => { stopped++; link.close(); };
  host.bind(close);
  assert.throws(() => host.bind(close));
  link.accept(status());
  host.setVisible(false);
  host.setVisible(false);
  assert.throws(() => host.bind(close));
  host.setVisible(true);
  link.move(1);
  link.accept(status(1));
  tick(2000000);
  assert.equal(stopped, 1);
  assert.equal(writes.length, 1);
  assert.equal(updates.length, 1);
  assert.equal(ended(), 0);
  const next = () => stopped++;
  host.bind(next);
  host.release(close);
  host.stop();
  host.stop();
  assert.equal(stopped, 2);
  host.bind(close);
  host.release(close);
  host.stop();
  assert.equal(stopped, 2);
});

test('Page control expires at thirty minutes even when every refresh succeeds', t => {
  const { link, writes, tick, ended } = approved(t);
  link.accept(status(1, 1));
  for (let i = 1; i < 150; i++) {
    tick(12000);
    assert.equal(writes.length, i + 1);
    link.accept(status(1, 1));
  }
  tick(11999);
  assert.equal(ended(), 0);
  tick(1);
  assert.equal(ended(), 1);
  assert.equal(link.approved, false);
  assert.equal(writes.length, 150);
});
