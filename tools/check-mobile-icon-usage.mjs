import { readdirSync, readFileSync } from 'node:fs';
import { relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../', import.meta.url));
const uiRoots = [
  'android/app/src/main/java',
  'harmony/controls/src/main/ets', 'harmony/entry/src/main/ets',
  'harmony/features/src/main/ets', 'harmony/platform/src/main/ets',
];

// Only stand-alone symbols in control arguments are suspect. Numbers, prose, formula
// input, data parsing, filenames and project font code points have other semantics.
const marker = /^(?:[+\-−×<>…‹›«»←-⇿\u2300-\u23ff\u2500-\u27ff\u2900-\u2bff\u22ee\u22ef\p{Extended_Pictographic}]\ufe0f?|\.\.\.)$/u;
const controlCall = /^(?:text|setText|icon|iconButton|action|tool|textButton|button|label|glyph|command|item|option|toolbarGlyph|iconGlyph|inkChoice|menuItem|iconView|setIcon|imageButton)$/i;
const quote = /\/\/[^\n]*|\/\*[\s\S]*?\*\/|"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])*'|[a-zA-Z_$][\w$]*|[(){}:,=+\n]/g;
function literal(token) {
  return token.slice(1, -1).replace(/\\u(?:\{([0-9A-Fa-f]{1,6})\}|([0-9A-Fa-f]{4}))/g,
    (raw, long, short) => {
      const code = Number.parseInt(long ?? short, 16);
      return code > 0x10ffff ? raw : String.fromCodePoint(code);
    });
}

// Track the argument owner across lines, including ternaries and Kotlin named parameters.
// Each nested call gets a new scope, so a nested calculator expression is left alone.
export function iconPlaceholders(source) {
  const results = [];
  const stack = [];
  let last = '', before = '', line = 1;
  for (const match of source.matchAll(quote)) {
    const token = match[0];
    if (token === '\n') { line++; continue; }
    if (token.startsWith('/')) {
      line += token.split('\n').length - 1;
      continue;
    }
    if (token === 'fallback' && stack.at(-1) === 'IconGlyph'
        && /^\s*:\s*[\w.]+\.(?:substring|slice|charAt)\(\s*0\s*(?:,\s*1\s*)?\)/.test(source.slice(match.index + token.length, match.index + token.length + 128)))
      results.push({ line, symbol: 'initial', owner: 'fallback' });
    if (token === '(') stack.push(last);
    if (token === '{') stack.push(/^(?:IconGlyph|ToolbarGlyph)$/.test(stack.at(-1)) ? stack.at(-1) : '');
    if (token === ')' || token === '}') stack.pop();
    if (token.startsWith('"') || token.startsWith("'")) {
      const raw = literal(token);
      const symbol = raw.trim();
      const owner = stack.at(-1) || '';
      const named = (last === '=' || last === ':') && /^(?:fallback|glyph|icon|text)$/i.test(before);
      const control = controlCall.test(owner);
      if (marker.test(symbol) && (named || control)) {
        const right = source.slice(match.index + token.length, match.index + token.length + 80).trimStart();
        // Preserve expressions such as zoom + '×', '−' + degrees + '°' and truncation marks.
        const unit = !named && /^(?:[+−×\-…]|\.\.\.)$/.test(symbol)
          && (last === '+' || right.startsWith('+') && !/^action$/i.test(owner));
        if (!unit) results.push({ line, symbol, owner: named ? before : owner });
      }
    }
    before = last;
    last = token;
  }
  return results;
}

function *files(path) {
  for (const entry of readdirSync(path, { withFileTypes: true })) {
    const file = resolve(path, entry.name);
    if (entry.isDirectory()) yield* files(file);
    else if (entry.isFile() && /\.(kt|ets|ts)$/.test(entry.name) && !entry.name.startsWith('Generated')) yield file;
  }
}

export function mobileIconIssues() {
  return uiRoots.flatMap(dir => [...files(resolve(root, dir))].flatMap(file =>
    iconPlaceholders(readFileSync(file, 'utf8')).map(issue => ({
      file: relative(root, file).split(sep).join('/'), ...issue
    }))));
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const issues = mobileIconIssues();
  for (const { file, line, symbol, owner } of issues)
    console.error(file + ':' + line + ' ' + owner + ' uses "' + symbol + '" as a control icon');
  console.log('Mobile UI symbol placeholders found', issues.length);
  process.exitCode = issues.length ? 1 : 0;
}
