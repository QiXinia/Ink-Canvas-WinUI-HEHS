// @parity src/InkCanvas.Ink/Rendering/FormulaLayout.cs
// Native formula primitives in em units. Y=0 is the baseline inside a Box.
// No command expands into source code, opens a resource or calls a platform API.
import { FORMULA_MAX_LENGTH, FORMULA_MAX_DEPTH, FORMULA_MAX_NODES, FORMULA_SYMBOLS } from './FormulaSymbols';

export enum FormulaMarkKind {
  Glyph = 0,
  Rule = 1,
  Root = 2,
  Fence = 3
}

export interface FormulaMark {
  Kind: number;
  Text: string;
  X: number;
  Y: number;
  Width: number;
  Height: number;
  Size: number;
}

export interface FormulaLayout {
  Mode: string;
  Plain: string;
  Width: number;
  Height: number;
  Baseline: number;
  Marks: FormulaMark[];
  Features: string[];
}

// Only preview strings may be abbreviated. The editor and archive use the original.
export function formulaPreview(value: string, limit: number = 512): string {
  if (value.length <= limit) return value;
  let end = Math.max(0, limit - 1);
  const tail = value.charCodeAt(end - 1);
  if (tail >= 0xd800 && tail <= 0xdbff) end--;
  return value.slice(0, end) + '…';
}

class Box {
  width: number = 0;
  above: number = 0;
  below: number = 0;
  plain: string = '';
  marks: FormulaMark[] = [];

  // Each parsed box moves into its parent exactly once.
  put(child: Box, x: number, y: number): void {
    this.width = Math.max(this.width, child.width + x);
    this.above = Math.max(this.above, child.above - y);
    this.below = Math.max(this.below, child.below + y);
    for (const mark of child.marks) {
      mark.X += x;
      mark.Y += y;
      this.marks.push(mark);
    }
  }

  mark(kind: number, text: string, x: number, y: number, width: number, height: number, size: number): void {
    this.marks.push({ Kind: kind, Text: text, X: x, Y: y, Width: width, Height: height, Size: size });
    this.width = Math.max(this.width, x + width);
    this.above = Math.max(this.above, -y);
    this.below = Math.max(this.below, y + height);
  }
}

function alphabetic(ch: string): boolean {
  return (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z');
}

function glyph(text: string, size: number): Box {
  const box = new Box();
  box.plain = text;
  let width = 0;
  for (let i = 0; i < text.length; i++) {
    const ch = text.charAt(i);
    if (ch.charCodeAt(0) >= 0x2e80) width += 1;
    else if ('ijl.,:;!| '.includes(ch)) width += 0.32;
    else if ('mwMW∑∏∞'.includes(ch)) width += 0.94;
    else if ('+-=≠≤≥×÷±→↔≈'.includes(ch)) width += 0.88;
    else width += 0.62;
  }
  box.mark(FormulaMarkKind.Glyph, text, 0, -0.82 * size, width * size, 1.06 * size, size);
  return box;
}

function space(width: number, text: string): Box {
  const box = new Box();
  box.width = width;
  box.plain = text;
  return box;
}

function fraction(top: Box, bottom: Box, size: number): Box {
  const box = new Box();
  const width = Math.max(top.width, bottom.width) + 0.32 * size;
  const axis = -0.24 * size;
  box.put(top, (width - top.width) / 2, axis - 0.14 * size - top.below);
  box.put(bottom, (width - bottom.width) / 2, axis + 0.14 * size + bottom.above);
  box.mark(FormulaMarkKind.Rule, '', 0, axis - 0.025 * size, width, 0.05 * size, size);
  box.plain = '(' + top.plain + ')/(' + bottom.plain + ')';
  return box;
}

function radical(body: Box, degree: Box | null, size: number): Box {
  const box = new Box();
  const width = 0.78 * size;
  const x = degree === null ? 0 : Math.max(0, degree.width - 0.34 * size);
  const top = -body.above - 0.12 * size;
  const height = body.below + 0.04 * size - top;
  box.mark(FormulaMarkKind.Root, '', x, top, width, height, size);
  box.mark(FormulaMarkKind.Rule, '', x + width - 0.02 * size, top, body.width + 0.14 * size, 0.05 * size, size);
  if (degree !== null) box.put(degree, 0, top + 0.35 * height - degree.below);
  box.put(body, x + width + 0.05 * size, 0);
  box.plain = (degree === null ? '' : degree.plain) + '√(' + body.plain + ')';
  return box;
}

function scripts(base: Box, upper: Box | null, lower: Box | null, size: number, plain: string): Box {
  const box = new Box();
  box.put(base, 0, 0);
  const start = base.width + 0.03 * size;
  const up = Math.max(0.53 * size, base.above - 0.26 * size);
  if (upper !== null) box.put(upper, start, -up);
  if (lower !== null) {
    let down = Math.max(0.3 * size, base.below + 0.08 * size);
    if (upper !== null) down = Math.max(down, upper.below - up + lower.above + 0.08 * size);
    box.put(lower, start, down);
  }
  box.plain = plain;
  return box;
}

function fenced(body: Box, left: string, right: string, size: number): Box {
  const box = new Box();
  const top = -body.above - 0.06 * size;
  const height = body.above + body.below + 0.12 * size;
  const width = Math.min(0.72 * size, 0.4 * size + 0.05 * height);
  if (left.length > 0) box.mark(FormulaMarkKind.Fence, left, 0, top, width, height, size);
  box.put(body, box.width, 0);
  if (right.length > 0) box.mark(FormulaMarkKind.Fence, right, box.width, top, width, height, size);
  box.plain = left + body.plain + right;
  return box;
}

function matrix(rows: Box[][], size: number, alignment: string): Box {
  const widths: number[] = [];
  const tops: number[] = [];
  const bottoms: number[] = [];
  const lines: string[] = [];
  for (const row of rows) {
    let top = 0.82 * size;
    let bottom = 0.24 * size;
    for (let c = 0; c < row.length; c++) {
      widths[c] = Math.max(widths[c] ?? 0, row[c].width);
      top = Math.max(top, row[c].above);
      bottom = Math.max(bottom, row[c].below);
    }
    tops.push(top);
    bottoms.push(bottom);
    lines.push(row.map((cell: Box): string => cell.plain).join(' '));
  }
  if (widths.length * rows.length > FORMULA_MAX_NODES) throw new Error('limit');
  const gap = 0.24 * size;
  let height = (rows.length - 1) * gap;
  for (let r = 0; r < rows.length; r++) height += tops[r] + bottoms[r];
  const box = new Box();
  let y = -height / 2 - 0.24 * size;
  box.above = -y;
  box.below = height + y;
  for (let r = 0; r < rows.length; r++) {
    y += tops[r];
    let x = 0.18 * size;
    for (let c = 0; c < widths.length; c++) {
      if (c < rows[r].length) {
        const cell = rows[r][c];
        const pad = widths[c] - cell.width;
        const align = alignment.charAt(c);
        box.put(cell, x + (align === 'l' ? 0 : align === 'r' ? pad : pad / 2), y);
      }
      x += widths[c] + 0.52 * size;
    }
    box.width = x - 0.34 * size;
    y += bottoms[r] + gap;
  }
  box.plain = lines.join('\n');
  return box;
}

class FormulaParser {
  private text: string;
  private at: number = 0;
  private nodes: number = 0;
  readonly features: string[] = [];

  constructor(text: string) { this.text = text; }

  private note(feature: string): void {
    if (!this.features.includes(feature)) this.features.push(feature);
  }

  private consume(depth: number): void {
    if (++this.nodes > FORMULA_MAX_NODES || depth > FORMULA_MAX_DEPTH) throw new Error('limit');
  }

  private starts(prefix: string): boolean { return this.text.startsWith(prefix, this.at); }
  private peek(): string { return this.text.charAt(this.at); }

  private expect(token: string): void {
    if (!this.starts(token)) throw new Error('syntax');
    this.at += token.length;
  }

  private skipSpaces(): void {
    while (this.at < this.text.length && this.peek().trim() === '') this.at++;
  }

  private command(): string {
    this.expect('\\');
    if (this.at >= this.text.length) throw new Error('syntax');
    const start = this.at;
    if (!alphabetic(this.peek())) return this.text.charAt(this.at++);
    while (alphabetic(this.peek())) this.at++;
    return this.text.slice(start, this.at);
  }

  private argument(depth: number, size: number): Box {
    this.skipSpaces();
    if (depth > FORMULA_MAX_DEPTH || this.at >= this.text.length) throw new Error('limit');
    let result: Box;
    if (this.peek() === '{') {
      this.at++;
      result = this.sequence(depth, size, 'group');
      this.expect('}');
    } else result = this.atom(depth, size);
    if (result.marks.length === 0) throw new Error('syntax');
    return result;
  }

  private rawGroup(depth: number): string {
    this.skipSpaces();
    this.expect('{');
    const start = this.at;
    let level = 1;
    while (this.at < this.text.length) {
      const ch = this.text.charAt(this.at++);
      if (ch === '\\') this.at++;
      if (ch === '{') level++;
      if (depth + level > FORMULA_MAX_DEPTH) throw new Error('limit');
      if (ch === '}' && --level === 0) return this.text.slice(start, this.at - 1);
    }
    throw new Error('syntax');
  }

  private delimiter(): string {
    this.skipSpaces();
    if (this.at >= this.text.length) throw new Error('syntax');
    const command = this.peek() === '\\';
    const token = command ? this.command() : this.text.charAt(this.at++);
    if (token === '.') return '';
    if (token === 'langle') return '⟨';
    if (token === 'rangle') return '⟩';
    if (token === 'lbrace') return '{';
    if (token === 'rbrace') return '}';
    if (token === 'vert' || token === 'lvert' || token === 'rvert') return '|';
    if (token === '|') return command ? '‖' : '|';
    if (token === 'Vert') return '‖';
    if ('()[]{}⟨⟩'.includes(token)) return token;
    throw new Error('literal');
  }

  private table(depth: number, size: number): Box {
    const env = this.rawGroup(depth);
    const types = ['matrix', 'pmatrix', 'bmatrix', 'Bmatrix', 'vmatrix', 'Vmatrix', 'cases',
      'array', 'aligned', 'align', 'gathered', 'smallmatrix'];
    const type = types.indexOf(env);
    if (type < 0) throw new Error('literal');
    let alignment = env === 'cases' ? 'll' : (env === 'align' || env === 'aligned') ? 'rl' : '';
    if (env === 'array') {
      this.skipSpaces();
      if (this.peek() === '{') {
        alignment = this.rawGroup(depth).replace(/[|\s]/g, '');
        if (!/^[lcr]*$/.test(alignment)) throw new Error('literal');
      }
    }
    const cellSize = env === 'smallmatrix' ? Math.max(0.38, size * 0.75) : size;
    const rows: Box[][] = [];
    let row: Box[] = [];
    for (;;) {
      this.consume(depth + 1);
      this.skipSpaces();
      row.push(this.sequence(depth + 1, cellSize, 'cell'));
      if (this.peek() === '&') {
        this.at++;
        continue;
      }
      rows.push(row);
      if (this.starts('\\\\')) {
        this.at += 2;
        row = [];
        continue;
      }
      this.expect('\\end{' + env + '}');
      break;
    }
    const body = matrix(rows, cellSize, alignment);
    this.note('matrix');
    if (type === 0 || type > 6) return body;
    this.note('fence');
    return fenced(body, ['', '(', '[', '{', '|', '‖', '{'][type],
      ['', ')', ']', '}', '|', '‖', ''][type], size);
  }

  private operator(depth: number, size: number): Box {
    const name = this.command();
    if (name === 'frac' || name === 'dfrac' || name === 'tfrac') {
      this.note('fraction');
      const reduced = Math.max(0.38, size * 0.86);
      const top = this.argument(depth + 1, reduced);
      return fraction(top, this.argument(depth + 1, reduced), size);
    }
    if (name === 'sqrt') {
      this.note('root');
      this.skipSpaces();
      let degree: Box | null = null;
      if (this.peek() === '[') {
        this.at++;
        degree = this.sequence(depth + 1, Math.max(0.38, size * 0.53), 'index');
        this.expect(']');
        if (degree.marks.length === 0) throw new Error('syntax');
      }
      return radical(this.argument(depth + 1, size), degree, size);
    }
    if (name === 'left') {
      const left = this.delimiter();
      const body = this.sequence(depth + 1, size, 'fence');
      if (this.command() !== 'right' || body.marks.length === 0) throw new Error('syntax');
      this.note('fence');
      return fenced(body, left, this.delimiter(), size);
    }
    if (name === 'right' || name === 'end') throw new Error('syntax');
    if (name === 'begin') return this.table(depth, size);
    if (['text', 'textrm', 'mbox', 'operatorname'].includes(name)) {
      const text = this.rawGroup(depth).replace(/\\([{}%_&#$])/g, '$1');
      return text ? glyph(text, size) : space(0, '');
    }
    if (['mathrm', 'mathbf', 'mathit', 'displaystyle', 'mathsf', 'boldsymbol', 'mathcal', 'mathbb'].includes(name)) {
      return this.argument(depth + 1, size);
    }
    if (name === '|') return glyph('‖', size);
    if (name === 'quad' || name === 'qquad') return space(size * (name === 'quad' ? 1 : 2), ' ');
    if ([',', ';', ':', ' '].includes(name)) return space(size * (name === ',' ? 0.17 : 0.28), ' ');
    if (name === '!') return space(0, '');
    if (name.length === 1 && '{}$%&_#^'.includes(name)) return glyph(name, size);
    const value = FORMULA_SYMBOLS.get(name);
    if (value === undefined) throw new Error('literal');
    const large = ['sum', 'prod', 'int', 'iint', 'iiint', 'oint', 'bigcup', 'bigcap'].includes(name);
    return glyph(value, large ? size * 1.18 : size);
  }

  private atom(depth: number, size: number): Box {
    this.consume(depth);
    const ch = this.peek();
    if (ch === '\\') return this.operator(depth, size);
    if (ch === '{') return this.argument(depth + 1, size);
    if (ch.length === 0 || '}^_'.includes(ch)) throw new Error('syntax');
    const start = this.at++;
    if (ch.trim().length === 0) {
      this.skipSpaces();
      return space(0.23 * size, this.text.slice(start, this.at));
    }
    if (ch === '&') return space(0.4 * size, ' ');
    if (ch === "'") return glyph('′', size);
    if ('<>!'.includes(ch) && this.peek() === '=') {
      this.at++;
      return glyph(ch === '<' ? '≤' : ch === '>' ? '≥' : '≠', size);
    }
    const code = ch.charCodeAt(0);
    const next = this.text.charCodeAt(this.at);
    if (code >= 0xd800 && code <= 0xdbff && next >= 0xdc00 && next <= 0xdfff) this.at++;
    return glyph(this.text.slice(start, this.at), size);
  }

  private sequence(depth: number, size: number, stop: string): Box {
    if (depth > FORMULA_MAX_DEPTH) throw new Error('limit');
    const result = new Box();
    while (this.at < this.text.length) {
      const ch = this.peek();
      if (stop === 'group' && ch === '}' || stop === 'index' && ch === ']') break;
      if (stop === 'fence' && this.starts('\\right') && !alphabetic(this.text.charAt(this.at + 6))) break;
      if (stop === 'cell' && (ch === '&' || this.starts('\\\\') || this.starts('\\end{'))) break;
      const base = this.atom(depth, size);
      let plain = base.plain;
      let upper: Box | null = null;
      let lower: Box | null = null;
      while (this.peek() === '^' || this.peek() === '_') {
        this.consume(depth);
        const token = this.text.charAt(this.at++);
        const arg = this.argument(depth + 1, Math.max(0.38, size * 0.68));
        if (token === '^' && upper === null) {
          upper = arg;
          this.note('superscript');
        } else if (token === '_' && lower === null) {
          lower = arg;
          this.note('subscript');
        } else throw new Error('syntax');
        plain += token + arg.plain;
      }
      const part = upper !== null || lower !== null ? scripts(base, upper, lower, size, plain) : base;
      result.put(part, result.width, 0);
      result.plain += part.plain;
    }
    return result;
  }

  parse(): Box {
    const result = this.sequence(0, 1, '');
    if (!result.marks.length || result.width <= 0) throw new Error('syntax');
    return result;
  }
}

function bodyOf(source: string): string {
  const text = source.trim();
  if (text.startsWith('$$') && text.endsWith('$$') && text.length >= 4) return text.slice(2, -2);
  if (text.startsWith('$') && text.endsWith('$') && text.length >= 2) return text.slice(1, -1);
  if (text.startsWith('\\(') && text.endsWith('\\)') || text.startsWith('\\[') && text.endsWith('\\]')) {
    return text.slice(2, -2);
  }
  return text;
}

// Invalid syntax and unsupported commands keep the exact editable input. A single
// literal mark gives callers a safe text fallback even for deeply nested input.
export function layoutFormula(source: string): FormulaLayout {
  let mode = 'fallback';
  if (source.length <= FORMULA_MAX_LENGTH) {
    try {
      const parser = new FormulaParser(bodyOf(source));
      const box = parser.parse();
      for (const mark of box.marks) mark.Y += box.above;
      return { Mode: 'layout', Width: box.width, Height: box.above + box.below, Baseline: box.above,
        Plain: box.plain.trim(), Marks: box.marks, Features: parser.features };
    } catch (error) {
      if ((error as Error).message === 'literal') mode = 'literal';
    }
  }
  const width = Math.max(1, Math.min(96, source.length * 0.62));
  const literal: FormulaMark = { Kind: FormulaMarkKind.Glyph, Text: source, X: 0, Y: 0, Width: width, Height: 1.1, Size: 1 };
  return { Mode: mode, Width: width, Height: 1.1, Baseline: 0.82, Plain: source, Marks: [literal], Features: [] };
}
