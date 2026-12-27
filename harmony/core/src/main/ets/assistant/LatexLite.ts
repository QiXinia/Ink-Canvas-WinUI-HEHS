// @parity src/InkCanvas.App/Views/InfoWindow.cs（Markdown 子集渲染的等价实现，LaTeX 为新增）
// 渐进式公式解析：容忍未闭合 $ / \frac 等半成输入；不能排版时降级为纯文本，不抛错、不闪烁。

import { layoutFormula } from './FormulaLayout';
import { FORMULA_MAX_EDITABLE } from './FormulaSymbols';

export enum FormulaKind {
  Text = 0,
  Inline = 1,
  Block = 2
}

export interface FormulaSegment {
  Kind: number;
  Text: string;
  Complete: boolean;
  Raw: string;
  Width?: number;
  Height?: number;
}

export interface FormulaProbe {
  SegmentCount: number;
  Incomplete: number;
  Plain: string;
}

export function latexToPlain(latex: string): string {
  return layoutFormula(latex).Plain;
}

export function latexIsRenderable(latex: string): boolean {
  return layoutFormula(latex).Mode === 'layout';
}

// Only promote a complete standalone expression. A mixed answer remains editable text.
export function assistantFormulaSource(explicit: string, answer: string, formulaMode: boolean): string {
  if (explicit.trim()) return explicit;
  const text = answer.trim();
  if (!text) return '';
  if (formulaMode) return text;
  if ((text.startsWith('\\(') && findClosing(text, 2, '\\)') === text.length - 2) ||
    (text.startsWith('\\[') && findClosing(text, 2, '\\]') === text.length - 2)) return text.slice(2, -2);
  const marker = text.startsWith('$$') ? '$$' : '$';
  if (text.startsWith(marker) && text.length > marker.length * 2 &&
    findClosing(text, marker.length, marker) === text.length - marker.length) {
    return text.slice(marker.length, -marker.length);
  }
  return '';
}

function collectFormula(results: string[], source: string, start: number, end: number): void {
  if (end <= start || end - start > FORMULA_MAX_EDITABLE) return;
  const value = source.slice(start, end);
  if (value.trim() && !results.includes(value)) results.push(value);
}

// Suggestions use only the latest answer, never the chat transcript. They become
// board objects only when the user selects one. Mirrors Android AssistantFormulas.
export function assistantFormulaCandidates(answer: string): string[] {
  const results: string[] = [];
  let cursor = 0;
  while (cursor < answer.length && results.length < 12) {
    if (answer.startsWith('```', cursor)) {
      const newline = answer.indexOf('\n', cursor + 3);
      if (newline < 0) break;
      const close = answer.indexOf('```', newline + 1);
      if (close < 0) break;
      const tag = answer.slice(cursor + 3, newline).trim().toLowerCase();
      if (tag === 'math' || tag === 'latex' || tag === 'tex') {
        let end = close;
        if (answer.charAt(end - 1) === '\n') end--;
        if (answer.charAt(end - 1) === '\r') end--;
        collectFormula(results, answer, newline + 1, end);
      }
      cursor = close + 3;
      continue;
    }
    let marker = '';
    if (answer.charAt(cursor) === '`') marker = '`';
    else if (answer.startsWith('\\(', cursor)) marker = '\\)';
    else if (answer.startsWith('\\[', cursor)) marker = '\\]';
    else if (answer.startsWith('$$', cursor)) marker = '$$';
    else if (answer.charAt(cursor) === '$') marker = '$';
    else {
      cursor += answer.charAt(cursor) === '\\' ? 2 : 1;
      continue;
    }
    const start = cursor + marker.length;
    const close = findClosing(answer, start, marker);
    if (close < 0) break;
    const plausible = marker !== '$' || (answer.charAt(start).trim().length > 0 && answer.charAt(close - 1).trim().length > 0 &&
      !/[\r\n]/.test(answer.slice(start, close)));
    if (marker !== '`' && plausible) collectFormula(results, answer, start, close);
    cursor = close + marker.length;
  }
  if (!results.length && answer.length <= FORMULA_MAX_EDITABLE) {
    const text = answer.trim();
    if ((text.startsWith('\\') || /[\^_²³=∫∑√≤≥]/.test(text)) && !text.startsWith('\\(') &&
      !text.startsWith('\\[') && !/[$`:@。！？\r\n\u3400-\u9fff]/.test(text) &&
      (text.startsWith('\\') || !/(^|\s)[a-zA-Z]{3,}(\s|$)/.test(text))) {
      collectFormula(results, answer, 0, answer.length);
    }
  }
  return results;
}

function findClosing(text: string, offset: number, marker: string): number {
  for (let i = offset; i < text.length; i++) {
    if (text.startsWith(marker, i)) return i;
    if (text.charAt(i) === '\\') i++;
  }
  return -1;
}

// Recognise both dollar and bracket delimiters without treating an escaped
// dollar sign in a normal sentence as an unterminated formula.
export function splitFormulas(text: string): FormulaSegment[] {
  const segments: FormulaSegment[] = [];
  let cursor = 0;
  let textStart = 0;
  while (cursor < text.length) {
    const ch = text.charAt(cursor);
    const bracket = text.startsWith('\\(', cursor) || text.startsWith('\\[', cursor);
    if (ch !== '$' && !bracket) {
      cursor += ch === '\\' ? 2 : 1;
      continue;
    }
    const isBlock = text.startsWith('$$', cursor) || text.startsWith('\\[', cursor);
    const marker = bracket ? (isBlock ? '\\]' : '\\)') : (isBlock ? '$$' : '$');
    const openAt = cursor;
    const contentStart = cursor + marker.length;
    const closeAt = findClosing(text, contentStart, marker);
    if (textStart < openAt) {
      segments.push({ Kind: FormulaKind.Text, Text: text.substring(textStart, openAt), Complete: true, Raw: '' });
    }
    if (closeAt < 0) {
      segments.push({
        Kind: isBlock ? FormulaKind.Block : FormulaKind.Inline,
        Text: latexToPlain(text.substring(contentStart)),
        Complete: false,
        Raw: text.substring(contentStart)
      });
      textStart = text.length;
      cursor = text.length;
      break;
    }
    const raw = text.substring(contentStart, closeAt);
    const layout = layoutFormula(raw);
    segments.push({
      Kind: isBlock ? FormulaKind.Block : FormulaKind.Inline,
      Text: layout.Plain,
      Complete: layout.Mode === 'layout',
      Width: layout.Width,
      Height: layout.Height,
      Raw: raw
    });
    cursor = closeAt + marker.length;
    textStart = cursor;
  }
  if (textStart < text.length) {
    segments.push({ Kind: FormulaKind.Text, Text: text.substring(textStart), Complete: true, Raw: '' });
  }
  return segments;
}

export function formulaProbe(text: string): FormulaProbe {
  const segments = splitFormulas(text);
  let incomplete = 0;
  const parts: string[] = [];
  for (let i = 0; i < segments.length; i++) {
    if (!segments[i].Complete) {
      incomplete++;
    }
    parts.push(segments[i].Text);
  }
  return {
    SegmentCount: segments.length,
    Incomplete: incomplete,
    Plain: parts.join('')
  };
}
