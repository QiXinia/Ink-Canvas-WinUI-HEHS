import { FORMULA_MAX_EDITABLE } from '@inkcanvas/core';

export const FORMULA_TEMPLATES: string[][] = [
  ['a⁄b', '\\frac{', 'a', '}{b}'],
  ['√x', '\\sqrt{', 'x', '}'],
  ['x²', '^{', '2', '}'],
  ['xᵢ', '_{', 'i', '}'],
  ['π', '\\pi ', '', ''],
  ['θ', '\\theta ', '', ''],
  ['∑', '\\sum_{i=1}^{', 'n', '} i'],
  ['∫', '\\int_0^1 ', 'x', '\\,dx'],
  ['[⋯]', '\\begin{bmatrix}', 'a', '&b\\\\c&d\\end{bmatrix}']
];

export interface FormulaEdit {
  text: string;
  start: number;
  end: number;
}

function bisectsPair(text: string, index: number): boolean {
  const before = text.charCodeAt(index - 1);
  const after = text.charCodeAt(index);
  return before >= 0xd800 && before <= 0xdbff && after >= 0xdc00 && after <= 0xdfff;
}

// Wrap the selected term in a root or fraction. A script applies to the selection
// as a whole, or to the previous term if the selection is empty.
export function applyFormulaTemplate(text: string, first: number, last: number, template: string[]): FormulaEdit {
  let start = Math.max(0, Math.min(text.length, Math.min(first, last)));
  let end = Math.max(start, Math.min(text.length, Math.max(first, last)));
  if (bisectsPair(text, start)) start += start === end ? 1 : -1;
  if (bisectsPair(text, end)) end++;
  const selected = text.slice(start, end);
  const script = template[1] === '^{' || template[1] === '_{';
  let prefix = template[1];
  let content = template[2];
  let highlight = content.length > 0;
  if (script) {
    if (selected) prefix = '{' + selected + '}' + prefix;
    else if (!start || /[=+(\-*/{\s]/.test(text.charAt(start - 1))) prefix = 'x' + prefix;
  } else if (content && selected) {
    content = selected;
    highlight = false;
  }
  const part = prefix + content + template[3];
  const next = text.slice(0, start) + part + text.slice(end);
  if (next.length > FORMULA_MAX_EDITABLE) return { text: text, start: start, end: end };
  const caret = start + (highlight ? prefix.length : part.length);
  return { text: next, start: caret, end: caret + (highlight ? content.length : 0) };
}
