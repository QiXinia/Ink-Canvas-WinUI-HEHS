(() => {
  let runtime;

  function loadConverter() {
    if (runtime) return runtime;
    runtime = fetch('x2t.wasm.gz').then(async (response) => {
      if (!response.ok || !response.body) throw new Error('无法读取旧版 Office 转换器');
      const wasm = await new Response(response.body.pipeThrough(new DecompressionStream('gzip'))).arrayBuffer();
      return new Promise((resolve, reject) => {
        const script = document.createElement('script');
        window.Module = {
          wasmBinary: new Uint8Array(wasm),
          onRuntimeInitialized: () => {
            window.Module.wasmBinary = undefined;
            resolve(window.Module);
          },
          onAbort: reject
        };
        script.src = new URL('x2t.js', document.baseURI).href;
        script.onerror = () => reject(new Error('无法加载旧版 Office 转换器'));
        document.head.append(script);
      });
    });
    return runtime;
  }

  window.convertLegacyOffice = async (bytes, kind) => {
    const signature = [0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1];
    if (!signature.every((value, index) => bytes[index] === value)) {
      throw new Error('文件不是可识别的 Office 97–2003 文档');
    }
    const converter = await loadConverter();
    const fs = converter.FS;
    const directory = '/ink-canvas';
    if (!fs.analyzePath(directory).exists) fs.mkdir(directory);
    fs.mount(fs.filesystems.MEMFS, {}, directory);
    const format = kind === 'doc' ? 'docx' : 'pptx';
    const source = directory + '/input.' + kind;
    const target = directory + '/output.' + format;
    const params = directory + '/params.xml';
    try {
      fs.mkdir(directory + '/fonts');
      fs.mkdir(directory + '/themes');
      fs.writeFile(source, bytes);
      fs.writeFile(params, '<?xml version="1.0" encoding="UTF-8"?>' +
        '<TaskQueueDataConvert><m_sFileFrom>' + source + '</m_sFileFrom><m_sFileTo>' + target +
        '</m_sFileTo><m_sFontDir>' + directory + '/fonts/</m_sFontDir><m_sThemeDir>' + directory +
        '/themes</m_sThemeDir><m_sTempDir>' + directory + '</m_sTempDir></TaskQueueDataConvert>');
      if (converter.ccall('main1', 'number', ['string'], [params]) !== 0) {
        throw new Error('无法转换旧版 Office 文件，文件可能已加密或损坏');
      }
      if (fs.stat(target).size > 48 * 1024 * 1024) throw new Error('转换后的课件超过大小上限');
      return { bytes: fs.readFile(target), kind: format };
    } finally {
      fs.unmount(directory);
    }
  };
})();
