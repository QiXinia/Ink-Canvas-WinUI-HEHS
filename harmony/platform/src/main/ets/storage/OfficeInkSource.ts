// Same admission rules as Android PageInkSource. Only inspect container metadata, never
// decode or modify a stream. Unknown layouts can still be viewed, with manual PDF export.
interface FileEntry {
  first: number;
  length: number;
}

export type OfficeHeaderRead = (offset: number, count: number) => Uint8Array;

export function canRecoverOfficeInk(kind: string, length: number, read: OfficeHeaderRead): boolean {
  try {
    if (!/^(doc|ppt|pps)x?$/.test(kind) || length < 512 || length > 48 * 1024 * 1024) return false;
    const view = (pos: number, bytes: number): DataView => {
      if (pos < 0 || pos + bytes > length) throw new Error('Invalid file bounds');
      const part = read(pos, bytes);
      if (part.length !== bytes) throw new Error('Incomplete header');
      return new DataView(part.buffer, part.byteOffset, part.byteLength);
    };
    const header = view(0, 512);
    // OOXML admission also requires a successful renderer package and main-part check.
    if (kind.endsWith('x')) return header.getUint32(0, true) === 0x04034b50;
    if (header.getUint32(0, true) !== 0xe011cfd0 || header.getUint32(4, true) !== 0xe11ab1a1 ||
      header.getUint16(28, true) !== 0xfffe || header.getUint16(32, true) !== 6 ||
      header.getUint32(56, true) !== 4096 || header.getUint32(72, true) !== 0) return false;
    const shift = header.getUint16(30, true);
    if (shift !== 9 && shift !== 12) return false;
    const size = 1 << shift;
    const sectors = Math.floor(length / size) - 1;
    const sector = (id: number): number => {
      if (!Number.isInteger(id) || id < 0 || id >= sectors) throw new Error('Invalid CFB sector');
      return (id + 1) * size;
    };
    const count = header.getUint32(44, true);
    if (count < 1 || count > 109) return false;
    const fat: DataView[] = [];
    for (let i = 0; i < count; i++) {
      fat.push(view(sector(header.getInt32(76 + i * 4, true)), size));
    }
    const next = (id: number): number => {
      sector(id);
      return fat[Math.floor(id * 4 / size)].getInt32((id * 4) % size, true);
    };
    let dir = header.getInt32(48, true);
    const seen = new Set<number>();
    const files = new Map<string, FileEntry>();
    while (dir !== -2) {
      if (seen.has(dir) || seen.size >= 512) return false;
      seen.add(dir);
      const table = view(sector(dir), size);
      for (let offset = 0; offset < size; offset += 128) {
        const type = table.getUint8(offset + 66);
        if (type !== 2 && type !== 5) continue;
        if (type === 5 && (seen.size !== 1 || offset !== 0)) return false;
        const n = table.getUint16(offset + 64, true);
        if (n < 2 || n > 64 || n % 2 !== 0) return false;
        let name = '';
        for (let i = 0; i < n - 2; i += 2) name += String.fromCharCode(table.getUint16(offset + i, true));
        name = type === 5 ? 'root' : name.toLowerCase();
        if (name === 'encryptedpackage' || name === 'encryptioninfo') return false;
        if (type !== 5 && name !== 'worddocument' && name !== 'current user' && name !== 'powerpoint document') continue;
        if (files.has(name) || table.getUint32(offset + 124, true) !== 0) return false;
        const entry: FileEntry = { first: table.getInt32(offset + 116, true), length: table.getUint32(offset + 120, true) };
        if (entry.length > length) return false;
        files.set(name, entry);
      }
      dir = next(dir);
    }
    const block = (start: number, offset: number): number => {
      let id = start;
      for (let i = 0; i < Math.floor(offset / size); i++) {
        if (seen.has(id)) throw new Error('Cyclic CFB stream');
        seen.add(id);
        id = next(id);
      }
      sector(id);
      if (seen.has(id)) throw new Error('Overlapping CFB stream');
      return id;
    };
    const word = kind === 'doc';
    const source = files.get(word ? 'worddocument' : 'current user');
    if (!source || source.first < 0 || source.length < 32) return false;
    let head: DataView;
    if (source.length >= 4096) head = view(sector(source.first), 32);
    else {
      const root = files.get('root');
      const offset = source.first * 64;
      if (!root || offset + 32 > root.length) return false;
      head = view(sector(block(root.first, offset)) + offset % size, 32);
    }
    if (word) {
      return head.getUint16(0, true) === 0xa5ec && (head.getUint16(10, true) & 0x8100) === 0 &&
        head.getUint32(14, true) === 0;
    }
    // MS-PPT 2.3.2. The cleartext CurrentUserAtom token alone is insufficient for
    // PowerPoint 2002. Also require a UserEditAtom with no encryption session.
    const slides = files.get('powerpoint document');
    if (!slides || slides.length < 4096 || head.getUint32(0, true) !== 0x0ff60000 ||
      head.getUint32(8, true) !== 20 || head.getUint32(12, true) !== 0xe391c05f) return false;
    const edit = head.getUint32(16, true);
    if (edit + 36 > slides.length) return false;
    const id = block(slides.first, edit);
    const at = edit % size;
    const first = Math.min(8, size - at);
    const record = new Uint8Array(8);
    record.set(read(sector(id) + at, first));
    if (first < 8) record.set(read(sector(next(id)), 8 - first), first);
    const row = new DataView(record.buffer);
    return row.getUint32(0, true) === 0x0ff50000 && row.getUint32(4, true) === 0x1c;
  } catch { return false; }
}
