/** The accepted keypad grammar and score transitions are shared with Kotlin in shared/classroom/examples.json. */
class CalculatorParser {
  private source: string;
  private offset: number = 0;

  constructor(text: string) {
    this.source = text.replace(/×/g, '*').replace(/÷/g, '/').replace(/−/g, '-');
  }

  private next(): string {
    while (this.offset < this.source.length && this.source.charAt(this.offset).trim() === '') this.offset++;
    return this.source.charAt(this.offset);
  }

  private take(key: string): boolean {
    if (this.next() !== key) return false;
    this.offset++;
    return true;
  }

  private number(): number {
    const start = this.offset;
    let dot = false;
    let digits = 0;
    while (this.offset < this.source.length) {
      const c = this.source.charAt(this.offset);
      if (c === '.' && !dot) dot = true;
      else if (c >= '0' && c <= '9') digits++;
      else break;
      this.offset++;
    }
    if (digits === 0) throw new Error('Number expected');
    return Number(this.source.slice(start, this.offset));
  }

  private factor(level: number): number {
    let sign = 1;
    while (this.next() === '+' || this.next() === '-') {
      if (this.source.charAt(this.offset++) === '-') sign *= -1;
    }
    let value = 0;
    if (this.take('(')) {
      if (level >= 16) throw new Error('Nesting limit');
      value = this.expression(level + 1);
      if (!this.take(')')) throw new Error('Missing closing parenthesis');
    } else {
      value = this.number();
    }
    return sign * (this.take('%') ? value / 100 : value);
  }

  private term(level: number): number {
    let value = this.factor(level);
    while (this.next() === '*' || this.next() === '/') {
      const op = this.source.charAt(this.offset++);
      const right = this.factor(level);
      if (op === '/' && right === 0) throw new Error('Division by zero');
      value = op === '*' ? value * right : value / right;
      if (!Number.isFinite(value)) throw new Error('Out of range');
    }
    return value;
  }

  private expression(level: number): number {
    let value = this.term(level);
    while (this.next() === '+' || this.next() === '-') {
      const op = this.source.charAt(this.offset++);
      const right = this.term(level);
      value = op === '+' ? value + right : value - right;
    }
    return value;
  }

  parse(): number | null {
    const value = this.expression(0);
    return this.next() === '' && Number.isFinite(value) ? value : null;
  }
}

export function calculateClassroom(text: string): number | null {
  if (text.length === 0 || text.length > 128) return null;
  try {
    return new CalculatorParser(text).parse();
  } catch (_) {
    return null;
  }
}

/** Plain decimal output can be used as the first operand of the next calculation. */
export function classroomDecimal(value: number): string {
  if (value === 0) return '0';
  const rounded = Number(value.toPrecision(14)).toString();
  const e = rounded.indexOf('e');
  if (e < 0) return rounded;
  const sign = value < 0 ? '-' : '';
  const digits = rounded.slice(sign.length, e).replace('.', '');
  const position = Number(rounded.slice(e + 1)) + 1;
  if (position <= 0) return sign + '0.' + '0'.repeat(-position) + digits;
  if (position >= digits.length) return sign + digits + '0'.repeat(position - digits.length);
  return sign + digits.slice(0, position) + '.' + digits.slice(position);
}

interface ScoreSnapshot {
  labels: string[];
  values: number[];
}

export class ClassroomScores {
  private values: number[] = [];
  private names: string[] = [];
  private history: ScoreSnapshot[] = [];

  constructor(count: number = 2) {
    this.values = new Array<number>(this.clamp(count)).fill(0);
    this.names = new Array<string>(this.values.length).fill('');
  }

  private clamp(count: number): number {
    return Number.isFinite(count) ? Math.max(2, Math.min(8, Math.floor(count))) : 2;
  }

  private remember(): void {
    if (this.history.length === 64) this.history.shift();
    this.history.push({ labels: this.names.slice(), values: this.values.slice() });
  }

  get scores(): number[] { return this.values.slice(); }
  get labels(): string[] { return this.names.slice(); }
  get canUndo(): boolean { return this.history.length > 0; }

  setTeams(count: number): void {
    const size = this.clamp(count);
    if (this.values.length === size) return;
    this.remember();
    this.values = this.values.slice(0, size);
    this.names = this.names.slice(0, size);
    while (this.values.length < size) { this.values.push(0); this.names.push(''); }
  }

  rename(team: number, text: string): void {
    if (!Number.isInteger(team) || team < 0 || team >= this.names.length) return;
    const label = text.trim().slice(0, 32);
    if (this.names[team] === label) return;
    this.remember();
    this.names[team] = label;
  }

  add(team: number, step: number): void {
    if (!Number.isInteger(team) || team < 0 || team >= this.values.length || Math.abs(step) !== 1) return;
    const next = this.values[team] + step;
    if (Math.abs(next) > 9999) return;
    this.remember();
    this.values[team] = next;
  }

  reset(): void {
    if (this.values.every((value: number) => value === 0)) return;
    this.remember();
    this.values.fill(0);
  }

  undo(): void {
    if (this.history.length === 0) return;
    const snapshot = this.history[this.history.length - 1];
    this.values = snapshot.values;
    this.names = snapshot.labels;
    this.history.pop();
  }
}
