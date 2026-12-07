import assert from 'node:assert/strict';
import test from 'node:test';
import { dispatchMcpJson } from '../harmony/platform/src/main/ets/net/McpProtocol.ts';

const calls = [];
const host = {
  status: () => 'board:1',
  addText: text => { calls.push(text); return true; }
};

function send(method, params = {}, id = 1) {
  return JSON.parse(dispatchMcpJson(JSON.stringify({ jsonrpc: '2.0', id, method, params }), host));
}

test('initialize negotiates a supported protocol version', () => {
  const result = send('initialize', { protocolVersion: '2025-06-18' }).result;
  assert.equal(result.protocolVersion, '2025-06-18');
  assert.equal(result.capabilities.tools.constructor, Object);
});

test('lists only the published local canvas tools', () => {
  const names = send('tools/list').result.tools.map(tool => tool.name);
  assert.deepEqual(names, ['canvas_status', 'insert_board_text']);
});

test('reads canvas status and inserts editable text', () => {
  assert.equal(send('tools/call', { name: 'canvas_status', arguments: {} }).result.content[0].text, 'board:1');
  assert.equal(send('tools/call', {
    name: 'insert_board_text', arguments: { text: '课堂标题' }
  }).result.isError, false);
  assert.deepEqual(calls, ['课堂标题']);
});

test('rejects invalid arguments and unknown methods', () => {
  assert.equal(send('tools/call', {
    name: 'insert_board_text', arguments: { text: '  ' }
  }).error.code, -32602);
  assert.equal(send('unknown/method').error.code, -32601);
});

test('handles malformed messages and notifications', () => {
  assert.equal(JSON.parse(dispatchMcpJson('{', host)).error.code, -32700);
  assert.equal(JSON.parse(dispatchMcpJson('{"id":"x","method":"ping"}', host)).error.code, -32600);
  assert.equal(dispatchMcpJson('{"jsonrpc":"2.0","method":"notifications/initialized"}', host), null);
});
