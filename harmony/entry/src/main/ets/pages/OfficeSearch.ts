export interface OfficeMatch {
  page: number;
  excerpt: string;
}

export const OFFICE_SEARCH_BATCH: number = 16;

export function parseOfficeMatches(payload: string, start: number, count: number): OfficeMatch[] {
  const rows = JSON.parse(payload) as Object[][];
  if (!Array.isArray(rows) || rows.length > count || count <= 0 || count > OFFICE_SEARCH_BATCH) {
    throw new Error('Invalid search result');
  }
  const matches: OfficeMatch[] = [];
  let last = start - 1;
  for (const row of rows) {
    if (!Array.isArray(row) || row.length !== 2) throw new Error('Invalid search result');
    const page = row[0] as number;
    const excerpt = row[1] as string;
    if (!Number.isInteger(page) || page <= last || page >= start + count ||
        typeof excerpt !== 'string' || excerpt.length > 220) throw new Error('Invalid search result');
    matches.push({ page: page, excerpt: excerpt });
    last = page;
  }
  return matches;
}

// Only the native presentation fallback lacks DOM text. Keep matching consistent with renderer.js.
export function nativeSlideExcerpt(lines: string[], query: string): string {
  const text = lines.join(' ').normalize('NFKC').replace(/\s+/g, ' ').trim();
  const needle = query.normalize('NFKC').replace(/\s+/g, ' ').trim().toLowerCase();
  const offset = text.toLowerCase().indexOf(needle);
  if (offset < 0 || !needle) return '';
  const first = Math.max(0, offset - 28);
  const last = Math.min(text.length, offset + Math.min(needle.length, 128) + 48);
  return (first ? '…' : '') + text.slice(first, last) + (last < text.length ? '…' : '');
}
