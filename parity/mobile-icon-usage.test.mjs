import test from 'node:test';
import assert from 'node:assert/strict';
import { iconPlaceholders, mobileIconIssues } from '../tools/check-mobile-icon-usage.mjs';

test('Control icons catch literal, escaped, ternary and fallback placeholders on both hosts', () => {
  const input = [
    "Button('×').onClick(close)",
    "Text(expanded ? '▴' : '▾')",
    "IconGlyph({ symbol: 'undo', fallback:",
    "  next ? '\\u21b6' : '↷', size: 22 })",
    "this.Action(title, WindowsGlyph.PageRight, '›', move)",
    'ui.action(caption, "📷")',
    'close.text = "\\u2715"',
    "IconGlyph({ symbol: '', fallback: label.substring(0, 1) })",
    "this.Glyph(WindowsGlyph.Close, '\\u{00D7}', 24)",
    "IconGlyph({ symbol: 'zoom', fallback: direction > 0 ? '+' : '−' })",
  ].join('\n');
  assert.deepEqual(iconPlaceholders(input).map(({ line, symbol }) => [line, symbol]), [
    [1, '×'], [2, '▴'], [2, '▾'], [4, '↶'], [4, '↷'], [5, '›'], [6, '📷'],
    [7, '✕'], [8, 'initial'], [9, '×'], [10, '+'], [10, '−'],
  ]);
});

test('The check preserves icon fonts, legitimate units, math, translated text and source comments', () => {
  const input = [
    '// Button("×")',
    "/* Text('‹') */ Text(t('app.next'))",
    'ui.action(title, "PositionToFront", caption = false)',
    'Text(scale.toFixed(1) + "×")',
    "Text(width + ' × ' + height)",
    "Text(label.slice(0, 12) + '…')",
    "Text('↔ 表示双向')",
    "const operators = ['+', '−', '×', '÷']",
    "editor.append('→')",
    "Button((angle > 0 ? '+' : '−') + Math.abs(angle) + '°')",
    "IconGlyph({ symbol: 'arrow_left', fallback: '', fluentCodepoint: WindowsGlyph.Back })",
    "Text('\\uF6A1').fontFamily(iconFont)",
    'val formula = if (key == "−") "-" else key',
    'Text(tr("toolbar.next"))',
  ].join('\n');
  assert.deepEqual(iconPlaceholders(input), []);
});

test('Mobile action controls and icon fallbacks do not display symbol placeholders', () => {
  assert.deepEqual(mobileIconIssues(), []);
});
