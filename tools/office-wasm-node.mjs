// Offline adapter for the clients' legacy-office.js. Accept package assets only.
import assert from 'node:assert/strict';
import vm from 'node:vm';

export function legacyConverter(wasm, glue, converter) {
  const baseURI = 'https://courseware.inkcanvas.invalid/renderer.html';
  const context = vm.createContext({
    TextEncoder, TextDecoder, URL, Response, DecompressionStream, setTimeout, clearTimeout,
    performance, crypto, location: new URL(baseURI),
    fetch: async url => {
      assert.equal(url, 'x2t.wasm.gz');
      return new Response(wasm);
    },
    document: {
      baseURI,
      createElement(tag) {
        assert.equal(tag, 'script');
        return { remove() {}, getAttribute(name) { return this[name]; } };
      },
      head: {
        append(script) {
          assert.equal(script.src, new URL('x2t.js', baseURI).href);
          context.document.currentScript = script;
          vm.runInContext(glue, context, { filename: 'assets/x2t.js' });
          context.document.currentScript = null;
        }
      }
    }
  });
  context.window = context;
  context.self = context;
  vm.runInContext(converter, context, { filename: 'assets/legacy-office.js' });
  return (bytes, kind) => context.convertLegacyOffice(bytes, kind);
}
