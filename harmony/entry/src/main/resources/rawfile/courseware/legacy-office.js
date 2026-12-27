(() => {

  // The packaged wasm uses a single fixed gzip member. Older WebViews without the native
  // decompressor can inflate the same raw DEFLATE payload through the already bundled JSZip.
  // This adapter is never used with imported documents or arbitrary URLs.
  async function unpackAsset(source) {
    const header = new DataView(source);
    const length = source.byteLength;
    if (length < 19 || length > 24 * 1024 * 1024 || header.getUint32(0, true) !== 0x00088b1f) {
      throw new Error('旧版 Office 转换器资源无效');
    }
    const size = header.getUint32(length - 4, true);
    if (!size || size > 64 * 1024 * 1024) throw new Error('旧版 Office 转换器资源大小无效');
    const compressed = length - 18;
    const directory = 31 + compressed;
    const end = directory + 47;
    const zip = new Uint8Array(end + 22);
    const data = new DataView(zip.buffer);
    const short = (offset, value) => data.setUint16(offset, value, true);
    const word = (offset, value) => data.setUint32(offset, value, true);
    // The local and central records describe one entry named "w".
    word(0, 0x04034b50);
    word(directory, 0x02014b50);
    short(directory + 4, 20);
    for (const at of [4, directory + 6]) {
      short(at, 20);
      short(at + 4, 8);
      word(at + 10, header.getUint32(length - 8, true));
      word(at + 14, compressed);
      word(at + 18, size);
      short(at + 22, 1);
    }
    zip[30] = zip[directory + 46] = 119;
    zip.set(new Uint8Array(source, 10, compressed), 31);
    word(end, 0x06054b50);
    short(end + 8, 1);
    short(end + 10, 1);
    word(end + 12, 47);
    word(end + 16, directory);
    const archive = await JSZip.loadAsync(zip, { checkCRC32: true });
    return await archive.file('w').async('uint8array');
  }

  async function loadBinary(signal) {
    const response = await fetch('x2t.wasm.gz', { signal });
    if (!response.ok) throw new Error('无法读取旧版 Office 转换器');
    if (typeof DecompressionStream === 'function' && typeof response.body?.pipeThrough === 'function') {
      const wasm = await new Response(response.body.pipeThrough(new DecompressionStream('gzip'))).arrayBuffer();
      return new Uint8Array(wasm);
    }
    return await unpackAsset(await response.arrayBuffer());
  }

  const loadError = '无法加载旧版 Office 转换器';
  const invalidFile = '无法转换旧版 Office 文件，文件可能已加密或损坏';
  const oversized = '转换后的课件超过大小上限';
  const conversionLimit = 18000;
  const timeoutError = '转换旧版 Office 文件超时';
  const cancelled = '请求已取消';

  // Read only the ordinary FAT-backed PowerPoint stream. Mini streams, extra
  // DIFAT sectors, damaged chains and unfamiliar layouts stay with x2t.
  function powerpointStream(bytes) {
    if (bytes.length < 1536) return;
    const file = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const u16 = at => file.getUint16(at, true);
    const u32 = at => file.getUint32(at, true);
    const shift = u16(30);
    if (![9, 12].includes(shift) || u16(28) !== 0xfffe || u32(44) > 109 || u32(56) !== 4096) return;
    const size = 1 << shift;
    const count = Math.floor(bytes.length / size) - 1;
    const occupied = new Set();
    const fat = [];
    const sector = id => {
      if (id >= count || occupied.has(id)) throw new Error('Invalid sector');
      occupied.add(id);
      return (id + 1) * size;
    };
    for (let i = 0; i < u32(44); ++i) fat.push(sector(u32(76 + i * 4)));
    const next = id => {
      const base = fat[Math.floor(id * 4 / size)];
      if (!base) throw new Error('Missing FAT');
      return u32(base + (id * 4 % size));
    };
    let entry;
    for (let id = u32(48); id !== 0xfffffffe; id = next(id)) {
      const base = sector(id);
      for (let at = base; at < base + size; at += 128) {
        if (bytes[at + 66] !== 2 || u16(at + 64) !== 40) continue;
        let name = '';
        for (let p = at; p < at + 38; p += 2) name += String.fromCharCode(u16(p));
        if (name !== 'PowerPoint Document') continue;
        if (entry) return;
        entry = at;
      }
    }
    if (!entry || u32(entry + 124)) return;
    const length = u32(entry + 120);
    if (length < 4096 || length > Math.min(bytes.length, 12 * 1024 * 1024)) return;
    const sectors = [];
    for (let id = u32(entry + 116); id !== 0xfffffffe; id = next(id)) {
      if (sectors.length * size >= length) return;
      sectors.push(sector(id));
    }
    if (sectors.length * size < length) return;
    const address = n => sectors[n >> shift] + (n & (size - 1));
    const word = n => bytes[address(n)] | (bytes[address(n + 1)] << 8);
    const number = n => word(n) + 65536 * word(n + 2);
    return { length, address, word, number };
  }

  // MS-PPT RoundTripColorMappingAtom stores a short UTF-8 DrawingML colour map. The worker
  // has no DOM. Accept only the simple ASCII, self-closing form with four distinct roles.
  // Never forward XML, namespace declarations or arbitrary attribute values to the viewer.
  function masterRoles(xml) {
    const tag = xml.trim().replace(/^<\?xml[^<>]{1,128}\?>\s*/, '');
    const head = /^<([A-Za-z][\w.-]{0,30}):clrMap\s/.exec(tag);
    if (!head || !tag.endsWith('/>')) return;
    const attrs = new Map();
    const field = /\s+([\w:.-]+)\s*=\s*(["'])([^<>&"']*)\2/y;
    let pos = head[0].length - 1;
    while (pos < tag.length - 2) {
      field.lastIndex = pos;
      const match = field.exec(tag);
      if (!match) break;
      if (attrs.has(match[1])) return;
      attrs.set(match[1], match[3]);
      pos = field.lastIndex;
    }
    if (tag.slice(pos).trim() !== '/>' || attrs.get('xmlns:' + head[1]) !==
        'http://schemas.openxmlformats.org/drawingml/2006/main') return;
    const roles = ['bg1', 'tx1', 'bg2', 'tx2'].map(key => attrs.get(key));
    if (roles.every(role => /^(?:dk|lt)[12]$/.test(role)) && new Set(roles).size === 4) return roles;
  }

  // A secondary main master may become a layout in the converted file. Record its shape
  // identifiers rather than assuming the order of records in a fast-saved presentation.
  function masterColors(masters, bytes, stream, records) {
    if (!masters.length || masters.length > 128) return;
    const maps = new Map();
    function collect(start, end, depth, ids) {
      if (depth > 24) throw new Error('Too many master groups');
      records(start, end, (type, version, from, to) => {
        if (type === 0xf002 || type === 0xf003) collect(from, to, depth + 1, ids);
        if (type === 0xf004) records(from, to, (kind, v, at, stop) => {
          if (kind !== 0xf00a || stop !== at + 8) return;
          const id = stream.number(at);
          if (id && ids.length < 256) ids.push(id);
        });
      });
    }
    for (const [start, end] of masters) {
      let mapping, canvas, duplicate = false;
      records(start, end, (type, version, from, to) => {
        if (type === 1036) {
          if (canvas) duplicate = true;
          canvas = [from, to];
        }
        if (type === 1039 && version === 0 && to - from <= 2048) {
          if (mapping) duplicate = true;
          let xml = '';
          for (let i = from; i < to; i++) xml += String.fromCharCode(bytes[stream.address(i)]);
          mapping = masterRoles(xml);
        }
      });
      if (duplicate || !canvas || !mapping) continue;
      const ids = [];
      collect(...canvas, 0, ids);
      for (const id of ids) {
        if (maps.size >= 8192) return;
        maps.set(id, maps.has(id) ? null : mapping);
      }
    }
    if (maps.size) return maps;
  }

  // The bundled binary aborts in its image encoder for monochrome OfficeArt
  // pattern fills. Send each referenced DIB as a tiled texture instead. Keep
  // the original foreground/background for DrawingML duotone after validation.
  function patternFills(bytes) {
    const stream = powerpointStream(bytes);
    if (!stream) return;
    const { address, word, number } = stream;
    const bitmaps = new Set();
    const edits = [];
    let recordsLeft = 150000;
    function records(start, end, visit) {
      for (let at = start; at + 8 <= end;) {
        const stop = at + 8 + number(at + 4);
        if (stop > end || --recordsLeft < 0) throw new Error('Invalid PPT records');
        visit(word(at + 2), word(at), at + 8, stop);
        at = stop;
      }
    }
    function pictures(type, version, start, end) {
      if (type === 0xf000) {
        records(start, end, (tag, v, from, to) => {
          if (tag !== 0xf001) return;
          let index = 0;
          records(from, to, (entry, ver, begin, finish) => {
            ++index;
            if (entry === 0xf007 && finish - begin >= 36 && bytes[address(begin)] === 7) bitmaps.add(index);
          });
        });
      }
    }
    function shape(start, end, palette) {
      let id, property, image, front, back;
      records(start, end, (type, version, from, to) => {
        if (type === 0xf00a && to - from === 8) id = number(from);
        const count = version >> 4;
        if (type !== 0xf00b || (version & 15) !== 3 || from + count * 6 > to) return;
        for (let i = 0; i < count; ++i) {
          const key = from + i * 6;
          const value = number(key + 2);
          switch (word(key)) {
            case 0x0180: if (value === 1) property = address(key + 2); break;
            case 0x0181: front = value; break;
            case 0x0183: back = value; break;
            case 0x4186: image = value; break;
          }
        }
      });
      if (id && property && image && edits.length < 4096) edits.push({ id, property, image, front, back, palette });
    }
    function drawing(start, end, palette, depth = 0) {
      if (depth > 24) throw new Error('Too many OfficeArt groups');
      records(start, end, (type, version, from, to) => {
        if (type === 0xf002 || type === 0xf003) drawing(from, to, palette, depth + 1);
        if (type === 0xf004) shape(from, to, palette);
      });
    }
    const masters = [];
    records(0, stream.length, (type, version, start, end) => {
      if (type === 1016 && version === 15 && masters.length <= 128) masters.push([start, end]);
      if (type !== 1000 && type !== 1006) return;
      const palette = [];
      records(start, end, (tag, v, from, to) => {
        if (tag === 1035) records(from, to, pictures);
        if (tag === 1036) drawing(from, to, palette);
        if (tag === 2032 && v === 0x10 && to - from === 32) {
          for (let index = 0; index < 8; ++index) palette[index] = number(from + 4 * index);
        }
      });
    });
    function color(value, palette) {
      if (value >>> 24 === 8) value = palette[value & 255];
      if (value === undefined || value > 0xffffff) return;
      return [value & 255, value >> 8 & 255, value >> 16 & 255]
        .map(channel => channel.toString(16).padStart(2, '0')).join('');
    }
    let copy;
    const patterns = new Map();
    for (const edit of edits) {
      if (!bitmaps.has(edit.image)) continue;
      copy ??= new Uint8Array(bytes);
      copy[edit.property] = 2;
      const light = color(edit.front, edit.palette);
      const dark = color(edit.back, edit.palette);
      if (light && dark) patterns.set(edit.id, [dark, light]);
    }
    let colorMaps;
    try { colorMaps = masterColors(masters, bytes, stream, records); }
    catch { /* Keep validated texture fixes even if a master cannot be inspected. */ }
    if (copy || colorMaps) return { copy, patterns: copy ? patterns : undefined, colorMaps };
  }

  function convert(converter, { bytes, kind, rtf, format }) {
    const fs = converter.FS;
    const directory = '/ink-canvas';
    if (!fs.analyzePath(directory).exists) fs.mkdir(directory);
    fs.mount(fs.filesystems.MEMFS, {}, directory);
    const source = directory + '/input.' + (rtf ? 'rtf' : kind);
    const target = directory + '/output.' + format;
    const params = directory + '/params.xml';
    try {
      fs.mkdir(directory + '/fonts');
      fs.mkdir(directory + '/themes');
      let fills;
      if (format === 'pptx') {
        try { fills = patternFills(bytes); } catch { /* Leave an unrecognized structure to x2t. */ }
      }
      fs.writeFile(source, fills?.copy ?? bytes);
      fs.writeFile(params, '<?xml version="1.0" encoding="UTF-8"?>' +
        '<TaskQueueDataConvert><m_sFileFrom>' + source + '</m_sFileFrom><m_sFileTo>' + target +
        '</m_sFileTo><m_sFontDir>' + directory + '/fonts/</m_sFontDir><m_sThemeDir>' + directory +
        '/themes</m_sThemeDir><m_sTempDir>' + directory + '</m_sTempDir></TaskQueueDataConvert>');
      if (converter.ccall('main1', 'number', ['string'], [params]) !== 0) {
        throw new Error(invalidFile);
      }
      if (fs.stat(target).size > 48 * 1024 * 1024) throw new Error(oversized);
      return { bytes: fs.readFile(target), kind: format, patterns: fills?.patterns, colorMaps: fills?.colorMaps };
    } finally {
      fs.unmount(directory);
    }
  }

  // Use this same allowlisted resource as a classic worker. Each worker gets its own
  // Emscripten globals, including classes that cannot be redeclared after an abort.
  if (typeof document === 'undefined') {
    self.onmessage = ({ data }) => {
      if (data.wasm) {
        self.Module = {
          wasmBinary: data.wasm,
          onRuntimeInitialized() {
            self.Module.wasmBinary = undefined;
            self.postMessage({ ready: true });
          },
          onAbort() { self.postMessage({ error: invalidFile }); }
        };
        try {
          importScripts('x2t.js');
          self.postMessage({ imported: true });
        } catch {
          self.postMessage({ unsupported: true, wasm: data.wasm }, [data.wasm.buffer]);
        }
        return;
      }
      try {
        const result = convert(self.Module, data);
        self.postMessage(result, [result.bytes.buffer]);
      } catch (error) {
        self.postMessage({ error: error?.message === oversized ? oversized : invalidFile });
      }
    };
    self.postMessage({ online: true });
    return;
  }

  let worker;
  let idle;
  let unavailable = typeof Worker !== 'function' || typeof AbortController !== 'function';
  let active;
  function releaseWorker() {
    clearTimeout(idle);
    worker?.terminate();
    worker = null;
  }
  function inWorker(input, current) {
    clearTimeout(idle);
    const starting = !worker;
    if (starting) {
      try {
        worker = new Worker(new URL('legacy-office.js', document.baseURI).href);
      } catch {
        unavailable = true;
        return Promise.resolve(null);
      }
    }
    return new Promise((resolve, reject) => {
      const controller = new AbortController();
      const task = worker;
      let sent = false;
      let done = false;
      const finish = (error, result) => {
        if (done) return;
        done = true;
        clearTimeout(startup);
        clearTimeout(timeout);
        clearInterval(poll);
        controller.abort();
        task.onmessage = task.onerror = task.onmessageerror = null;
        if (result?.bytes) idle = setTimeout(releaseWorker, 45000);
        else releaseWorker();
        if (error) reject(new Error(error));
        else resolve(result);
      };
      const unsupported = wasm => {
        // Never retry a submitted document on the UI thread, especially after a trap or timeout.
        if (sent) return finish(invalidFile);
        unavailable = true;
        finish(null, { wasm });
      };
      let startup = starting ? setTimeout(unsupported, 3000) : null;
      const timeout = setTimeout(() => finish(timeoutError), conversionLimit);
      const poll = setInterval(() => { if (!current()) finish(cancelled); }, 100);
      const submit = () => {
        if (!current()) return finish(cancelled);
        sent = true;
        try { task.postMessage(input); } catch { finish(invalidFile); }
      };
      task.onerror = event => { event.preventDefault(); unsupported(); };
      task.onmessageerror = () => unsupported();
      task.onmessage = async ({ data }) => {
        if (done) return;
        if (!current()) return finish(cancelled);
        if (data.unsupported) return unsupported(data.wasm);
        if (data.imported) return clearTimeout(startup);
        if (data.online) {
          clearTimeout(startup);
          try {
            const wasm = await loadBinary(controller.signal);
            if (done) return;
            startup = setTimeout(unsupported, 3000);
            task.postMessage({ wasm }, [wasm.buffer]);
          } catch { finish(loadError); }
        } else if (data.ready) submit();
        else if (data.error) finish(data.error);
        else finish(null, data);
      };
      if (!starting) submit();
    });
  }

  // Some WebViews intercept the main document's resources but not worker scripts.
  // Keep the original local loader for those engines. Never re-inject a classic
  // script whose top-level declarations are already bound in the document.
  let fallback;
  let aborted = false;
  function loadConverter(binary) {
    if (aborted) throw new Error('旧版 Office 转换器已中断，请重新打开查看器');
    if (fallback) return fallback;
    const controller = typeof AbortController === 'function' ? new AbortController() : null;
    const loading = new Promise((resolve, reject) => {
      const script = document.createElement('script');
      let stopped = false;
      const failed = () => {
        stopped = true;
        clearTimeout(timer);
        controller?.abort();
        if (window.Module) window.Module.wasmBinary = undefined;
        script.remove();
        reject(new Error(loadError));
      };
      const timer = setTimeout(() => { aborted = script.isConnected; failed(); }, conversionLimit);
      const asset = binary ? Promise.resolve(binary) : loadBinary(controller?.signal);
      asset.then(wasm => {
        if (stopped) return;
        window.Module = {
          wasmBinary: wasm,
          onRuntimeInitialized: () => {
            clearTimeout(timer);
            window.Module.wasmBinary = undefined;
            script.remove();
            resolve(window.Module);
          },
          onAbort: () => { aborted = true; failed(); }
        };
        script.src = new URL('x2t.js', document.baseURI).href;
        script.onerror = failed;
        document.head.append(script);
      }).catch(failed);
    });
    fallback = loading;
    loading.catch(() => { if (fallback === loading) fallback = null; });
    return loading;
  }

  async function run(input, current) {
    const result = unavailable ? null : await inWorker(input, current);
    if (result?.bytes) return result;
    if (!current()) throw new Error(cancelled);
    const converter = await loadConverter(result?.wasm);
    if (!current()) throw new Error(cancelled);
    try { return convert(converter, input); }
    catch (error) { throw new Error(error?.message === oversized ? oversized : invalidFile); }
  }

  window.convertLegacyOffice = async (bytes, kind, current = () => true) => {
    if (!['doc', 'ppt', 'pps'].includes(kind)) throw new Error('未知的旧版 Office 类型');
    const format = kind === 'doc' ? 'docx' : 'pptx';
    // Some exporters keep the .doc/.ppt suffix while emitting OOXML. Keep these in the
    // normal bounded ZIP validation path. A .doc containing RTF goes through x2t as RTF.
    if ([0x50, 0x4b, 3, 4].every((value, index) => bytes[index] === value)) return { bytes, kind: format };
    const rtf = kind === 'doc' && /^\{\\rtf\d/.test(String.fromCharCode(...bytes.subarray(0, 10)));
    const signature = [0xd0, 0xcf, 0x11, 0xe0, 0xa1, 0xb1, 0x1a, 0xe1];
    if (!rtf && !signature.every((value, index) => bytes[index] === value)) {
      throw new Error('文件不是可识别的 Office 97–2003 文档');
    }
    while (active) await active.catch(() => {});
    if (!current()) throw new Error(cancelled);
    const task = run({ bytes, kind, rtf, format }, current);
    active = task;
    try { return await task; }
    finally { if (active === task) active = null; }
  };
})();
