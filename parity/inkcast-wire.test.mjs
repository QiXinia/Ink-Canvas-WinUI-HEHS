import assert from 'node:assert/strict';
import test from 'node:test';
import { InkCastFrames, inkCastCertificatePem, inkCastGreeting, parseInkCastInvitation }
  from '../harmony/entry/src/main/ets/pages/InkCastWire.ts';

const check = '{"Version":2,"Type":"check","Number":"003141"}\n';
const ready = '{"Version":2,"Type":"ready"}\n';
const ack = '{"Version":2,"Type":"received"}\n';
const action = '{"Version":1,"Action":"ink.insert","Strokes":[{"Color":4278190080,"Width":3,"Points":[[0,0,0.5,3,0]]}]}';
const fields = ['INKCAST2', 'pull', '192.168.1.7', '51230', '120001', 'a'.repeat(32), 's'.repeat(256)];

test('InkCast invitation parser bounds the address, lifetime, protocol and credentials', () => {
  const invitation = parseInkCastInvitation(fields.join('|'), 1);
  assert.equal(invitation.sends, false);
  assert.equal(invitation.address, '192.168.1.7');
  assert.ok(inkCastCertificatePem(invitation).startsWith('-----BEGIN CERTIFICATE-----\n'));
  assert.equal(JSON.parse(inkCastGreeting(invitation)).Mode, 'pull');
  for (const [index, value] of [
    [0, 'INKCAST1'], [1, 'clear'], [2, '0.0.0.0'], [2, '192.168.01.6'], [2, 'localhost'],
    [2, '127.0.0.2'], [2, '10.999.0.4'], [2, '172.32.0.2'], [2, '203.0.113.4'], [2, 'https://example.invalid/'],
    [3, '22'], [3, '65536'], [3, '0x4096'], [4, '1'], [4, '150002'], [4, '02'], [5, 'short'],
    [5, 'a'.repeat(31) + '/'], [6, 'short'], [6, 's'.repeat(257)], [6, 's'.repeat(1600)]
  ]) {
    const changed = fields.slice();
    changed[index] = value;
    assert.throws(() => parseInkCastInvitation(changed.join('|'), 1));
  }
});

test('InkCast sends only after the verification number and host approval, and needs a receipt', () => {
  const transfer = new InkCastFrames(action);
  assert.equal(transfer.accept(check.slice(0, 6)), '');
  assert.equal(transfer.number, '');
  assert.equal(transfer.accept(check.slice(6)), '');
  assert.equal(transfer.number, '003141');
  assert.equal(transfer.accept(ready), action + '\n');
  assert.equal(transfer.done, false);
  assert.equal(transfer.accept(ack), '');
  assert.equal(transfer.done, true);
  assert.equal(transfer.incoming, null);
  assert.throws(() => transfer.accept(ack));
});

test('InkCast incoming action handles fragmented TLS records and never accepts extra operations', () => {
  for (const size of [1, 2, 4, 17, 64, 4096]) {
    const transfer = new InkCastFrames('');
    const all = check + ready + action + '\n';
    let response = '';
    for (let i = 0; i < all.length; i += size) response += transfer.accept(all.slice(i, i + size));
    assert.equal(response, ack);
    assert.equal(transfer.incoming.Strokes.length, 1);
    assert.equal(transfer.done, true);
  }
  for (const malformed of [ready, check + check, check + 'f'.repeat(129), check + ready + 'ü',
    check + ready + action.replace('ink.insert', 'clear') + '\n',
    check + ready + action + '\n' + action + '\n',
    check + ready + 'f'.repeat(1024 * 1024 + 1),
    check.replace('003141', '1234ab'), check.replace('003141', '1234567')]) {
    assert.throws(() => new InkCastFrames('').accept(malformed));
  }
  assert.throws(() => new InkCastFrames(action).accept(check + ready + ack));
});
