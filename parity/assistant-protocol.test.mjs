import test from 'node:test';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
import {
  AssistantProtocol as Protocol, AssistantEventType as Type, AssistantRole, SseParser,
  assistantEndpoint, assistantHeaders, assistantProviderBody
} from '@inkcanvas/core';
import { loadAdapter } from './node/arkts-adapter.mjs';

const url = file => new URL('../harmony/platform/src/main/ets/assistant/' + file + '.ets', import.meta.url);
const kits = {
  '@kit.NetworkKit': 'export const http = { RequestMethod: {POST: "POST"}, HttpDataType: {}, createHttp: () => globalThis.testRequest };',
  '@kit.BasicServicesKit': 'export class BusinessError extends Error {}',
  '@kit.AssetStoreKit': 'export const asset = globalThis.testAssets;'
};
const secrets = new Map();
globalThis.testAssets = {
  Tag: { ALIAS: 1, SECRET: 2, ACCESSIBILITY: 3, RETURN_TYPE: 4 }, ReturnType: { ALL: 0 },
  Accessibility: { DEVICE_UNLOCKED: 2 }, ErrorCode: { NOT_FOUND: 24000002 },
  add: async map => {
    assert.equal(map.get(3), 2);
    secrets.set(map.get(1).toString(), map.get(2).slice());
  },
  query: async map => {
    const data = secrets.get(map.get(1).toString());
    return data ? [new Map([[2, data.slice()]])] : [];
  },
  remove: async map => { secrets.delete(map.get(1).toString()); }
};
const { storeAssistantKey, readAssistantKey, removeAssistantKey } = await loadAdapter(url('AssistantKeyStore'), kits);
const { AiClient, buildPayload, buildPrompt, buildAssistantBody } = await loadAdapter(url('AiClient'), kits);
const endpoint = 'https://example.invalid/v1';
const request = {
  SessionId: 'session', Mode: 4, ImageBase64: 'AQI=', InkStrokes: [], Viewport: {},
  Messages: [
    { Role: AssistantRole.User, Text: 'Q1' }, { Role: AssistantRole.Assistant, Text: 'A1' },
    { Role: AssistantRole.User, Text: 'Q2' }
  ],
  Attachments: [{ Name: 'file.txt', Text: 'coursework' }, { Name: 'photo.jpg', Text: '', ImageBase64: 'AwQ=' }]
};

test('asset secrets are scoped to endpoint and protocol and can be removed', async () => {
  const id = await storeAssistantKey(endpoint, Protocol.Chat, 'unit-test-only');
  assert.equal(await readAssistantKey(id, endpoint, Protocol.Chat), 'unit-test-only');
  await assert.rejects(readAssistantKey(id, endpoint + '/other', Protocol.Chat));
  await assert.rejects(readAssistantKey(id, endpoint, Protocol.Google));
  await assert.rejects(storeAssistantKey('http://example.invalid/', Protocol.Chat, 'unit-test-only'));
  await assert.rejects(storeAssistantKey(endpoint, Protocol.Chat, 'bad\nheader'));
  await removeAssistantKey(id);
  assert.equal(secrets.size, 0);
  await assert.rejects(readAssistantKey(id, endpoint, Protocol.Chat));
});

test('a reviewed image and a typed question keep their selected visual task on every model protocol', () => {
  for (const mode of [1, 2, 3]) {
    const history = { ...request, ImageBase64: '', Mode: mode, InitialMode: 4, Messages: [
      { Role: AssistantRole.User, Text: 'transcribe-this-question' }
    ] };
    for (const protocol of [Protocol.Gateway, Protocol.Chat, Protocol.Responses, Protocol.Anthropic, Protocol.Google]) {
      const body = buildAssistantBody(history, protocol, 'demo');
      assert.equal(body.split('AwQ=').length, 2);
      assert.equal(body.split('transcribe-this-question').length, 2);
      if (protocol === Protocol.Gateway) assert.equal(JSON.parse(body).mode, ['', 'formula', 'solve', 'shape'][mode]);
      else assert.equal(body.split(buildPrompt(mode)).length, 2, protocol);
    }
    assert.equal(history.Messages[0].Text, 'transcribe-this-question');
  }
});

test('follow-ups after automatic recognition retain the original prompt and send each answer once', () => {
  const history = {
    ...request, InitialMode: 1, Messages: [{ Role: AssistantRole.Assistant, Text: 'A1' }, { Role: AssistantRole.User, Text: 'Q2' }]
  };
  for (const protocol of [Protocol.Gateway, Protocol.Chat, Protocol.Responses, Protocol.Anthropic, Protocol.Google]) {
    const payload = JSON.parse(protocol === Protocol.Gateway ? buildPayload(history, 'demo') :
      assistantProviderBody(history, protocol, 'demo', 'system', buildPrompt(history.InitialMode)));
    const turns = (payload.messages ?? payload.input ?? payload.contents).filter(m => m.role !== 'system');
    assert.equal(turns.length, 3);
    assert.equal(turns[0].role, 'user');
    assert.equal(turns[0].content ?? turns[0].parts[0].text, buildPrompt(1));
    assert.equal(turns[1].content ?? turns[1].parts[0].text, 'A1');
    assert.match(JSON.stringify(turns[2]), /Q2/);
  }
});

// Android's AssistantWireTest reads the same replay records.
const cases = JSON.parse(readFileSync(new URL('../shared/assistant/providers.json', import.meta.url), 'utf8'))
  .map(({protocol, suffix, header, frame}) => [Protocol[protocol], suffix, header, frame]);
assert.deepEqual(cases.map(entry => entry[0]), [Protocol.Chat, Protocol.Responses, Protocol.Anthropic, Protocol.Google]);
for (const [protocol, suffix, header, frame] of cases) {
  test('direct provider request, images and split stream ' + suffix, () => {
    assert.equal(assistantEndpoint(endpoint, protocol, 'demo'), endpoint + suffix);
    assert.match(assistantHeaders(protocol, 'fake')[header], /fake$/);
    const body = assistantProviderBody(request, protocol, 'demo', 'system', 'default');
    const payload = JSON.parse(body);
    const messages = payload.messages ?? payload.input ?? payload.contents;
    assert.equal(messages.at(-1).role, 'user');
    assert.equal(messages.at(-2).role, protocol === Protocol.Google ? 'model' : 'assistant');
    for (const word of ['Q1', 'A1', 'Q2', 'coursework', 'AQI=', 'AwQ=']) assert.ok(body.includes(word));
    assert.ok(!body.includes('session'));
    if (protocol === Protocol.Responses) assert.equal(payload.store, false);
    const parser = new SseParser(protocol);
    const data = 'data: {"choices":[{"delta":{"role":"assistant"}}]}\r\n\r\ndata: ' + JSON.stringify(frame)
      + '\n\ndata: {"type":"tool_call","id":"id","name":"not-enabled","arguments":{}}\n\ndata: [DONE]';
    const events = [...data].flatMap(c => parser.push(c)).concat(parser.flush());
    assert.deepEqual(events.map(e => e.Type), [Type.Token, Type.Done]);
    assert.equal(events[0].Text, '正文');
  });
}

function mockStream() {
  const handlers = {};
  const result = Promise.withResolvers();
  const started = Promise.withResolvers();
  globalThis.testRequest = {
    on: (name, callback) => { handlers[name] = callback; },
    requestInStream(url, options) { started.resolve({ url, options }); return result.promise; },
    destroy() { this.destroyed = true; }
  };
  const events = [];
  const client = new AiClient({ Protocol: Protocol.Chat, Endpoint: endpoint, Model: 'demo', TimeoutMs: 2000, CredentialId: '' });
  const stream = client.start(request, event => events.push(event.Text), message => events.push('error:' + message), () => events.push('done'));
  return { handlers, result, events, stream, started: started.promise };
}

for (const statusFirst of [false, true]) {
  test('waits for both HTTP status and stream end, status first = ' + statusFirst, async () => {
    const { handlers, result, events, started } = mockStream();
    const { options } = await started;
    assert.equal(options.maxRedirects, 0);
    if (statusFirst) { result.resolve(200); await Promise.resolve(); }
    assert.deepEqual(events, []);
    const encoded = new TextEncoder().encode('data: {"choices":[{"delta":{"content":"中文"}}]}');
    for (const byte of encoded) handlers.dataReceive(Uint8Array.of(byte).buffer);
    handlers.dataEnd();
    if (!statusFirst) { assert.deepEqual(events, []); result.resolve(200); }
    await Promise.resolve();
    assert.deepEqual(events, ['中文', 'done']);
    handlers.dataEnd();
    assert.equal(events.length, 2);
  });
}

test('empty or failed streams never report success and abort ignores late data', async () => {
  for (const status of [200, 403, 0]) {
    const { handlers, result, events, stream, started } = mockStream();
    await started;
    if (!status) stream.Abort();
    result.resolve(status || 200);
    handlers.dataEnd();
    await Promise.resolve();
    assert.equal(events.length, status ? 1 : 0);
    if (status) assert.ok(events[0].startsWith('error:'));
  }
});
