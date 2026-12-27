// Talk only to the newly spawned test process via inherited pipes. No debugging port.
export function fontProbe(browser, url) {
  const queue = new Map();
  let id = 0, session, pending = '';
  function ask(method, params = {}) {
    const call = ++id;
    const { promise, resolve, reject } = Promise.withResolvers();
    const timer = setTimeout(() => reject(Error('Timed out ' + method)), 15000);
    queue.set(call, { resolve, reject });
    browser.stdio[3].write(JSON.stringify({ id: call, method, params, sessionId: session }) + '\0');
    return promise.finally(() => { clearTimeout(timer); queue.delete(call); });
  }
  browser.stdio[4].setEncoding('utf8').on('data', data => {
    const frames = (pending + data).split('\0');
    pending = frames.pop();
    for (const frame of frames) {
      const { id, result, error } = JSON.parse(frame);
      if (error) queue.get(id)?.reject(Error(error.message));
      else queue.get(id)?.resolve(result);
    }
  });
  return async () => {
    if (!session) {
      const { targetInfos } = await ask('Target.getTargets');
      const page = targetInfos.find(t => t.type === 'page' && t.url === url);
      if (!page) throw Error('Isolated audit page not found');
      session = (await ask('Target.attachToTarget', { targetId: page.targetId, flatten: true })).sessionId;
      await ask('DOM.enable');
      await ask('CSS.enable');
    }
    const { root } = await ask('DOM.getDocument', { depth: 0 });
    const { nodeIds } = await ask('DOM.querySelectorAll', { nodeId: root.nodeId, selector: '#font-audit > span' });
    const fonts = {};
    for (const nodeId of nodeIds) {
      const data = await ask('CSS.getPlatformFontsForNode', { nodeId });
      for (const { familyName, isCustomFont, glyphCount } of data.fonts) {
        const key = (isCustomFont ? 'audit/' : 'system/') + familyName;
        fonts[key] = (fonts[key] || 0) + glyphCount;
      }
    }
    if (!Object.keys(fonts).length) throw Error('No fonts measured');
    return fonts;
  };
}
