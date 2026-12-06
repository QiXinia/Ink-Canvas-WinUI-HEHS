// 中文字面量提取器：扫描 src 的 C# 与 harmony 的 ArkTS/TS，输出按文件分组的报告。
// 用法：node tools/i18n-extract.mjs [--root <dir>]
// 输出：artifacts/i18n-report.json → { generatedAt, files: [{ path, literals: [{ line, text }] }], total }
// 说明：这是报告工具而非精确解析器；注释与 FileLog/Console 行按启发式跳过。
import { readFileSync, writeFileSync, readdirSync, existsSync, mkdirSync, statSync } from 'node:fs';
import { resolve, dirname, join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const REPORT_PATH = 'artifacts/i18n-report.json';
const EXCLUDED_DIRS = new Set(['bin', 'obj', 'build', 'oh_modules', 'Diagnostics']);
const SCAN_ROOTS = [
  { dir: 'src', exts: ['.cs'] },
  { dir: 'harmony', exts: ['.ets', '.ts'] },
];
const HAN_RE = /\p{Script=Han}/u;
const SUPPRESS_RE = /\b(?:FileLog|Console)\b/;

/**
 * 从一段源码文本中提取含汉字的字符串字面量。
 * 跳过 //、/* *\/ 注释以及 FileLog/Console 所在行。
 */
export function extractFromText(text) {
  const suppressed = text.split('\n').map((line) => SUPPRESS_RE.test(line));
  const literals = [];
  const n = text.length;
  let i = 0;
  let line = 1;

  while (i < n) {
    const c = text[i];

    if (c === '\n') {
      line++;
      i++;
      continue;
    }

    // 行注释
    if (c === '/' && text[i + 1] === '/') {
      let j = i + 2;
      while (j < n && text[j] !== '\n') j++;
      i = j;
      continue;
    }

    // 块注释
    if (c === '/' && text[i + 1] === '*') {
      let j = i + 2;
      while (j < n && !(text[j] === '*' && text[j + 1] === '/')) {
        if (text[j] === '\n') line++;
        j++;
      }
      i = Math.min(j + 2, n);
      continue;
    }

    const start = matchStringStart(text, i);
    if (start) {
      const startLine = line;
      const read = readString(text, start.contentStart, start.kind);
      const content = text.slice(start.contentStart, read.close);
      for (let k = i; k < read.end; k++) {
        if (text[k] === '\n') line++;
      }
      if (content.length > 0 && !suppressed[startLine - 1] && HAN_RE.test(content)) {
        literals.push({ line: startLine, text: content });
      }
      i = read.end;
      continue;
    }

    i++;
  }

  return literals;
}

function matchStringStart(text, i) {
  const c = text[i];
  if (c === '@') {
    if (text[i + 1] === '"') return { contentStart: i + 2, kind: 'verbatim' };
    if (text[i + 1] === '$' && text[i + 2] === '"') return { contentStart: i + 3, kind: 'verbatim' };
    return null;
  }
  if (c === '$') {
    if (text[i + 1] === '"') return { contentStart: i + 2, kind: 'normal' };
    if (text[i + 1] === '@' && text[i + 2] === '"') return { contentStart: i + 3, kind: 'verbatim' };
    return null;
  }
  if (c === '"' || c === "'") return { contentStart: i + 1, kind: 'normal' };
  if (c === '`') return { contentStart: i + 1, kind: 'template' };
  return null;
}

function readString(text, contentStart, kind) {
  const n = text.length;

  if (kind === 'verbatim') {
    let i = contentStart;
    while (i < n) {
      if (text[i] === '"') {
        if (text[i + 1] === '"') {
          i += 2;
          continue;
        }
        return { close: i, end: i + 1 };
      }
      i++;
    }
    return { close: n, end: n };
  }

  if (kind === 'template') {
    let i = contentStart;
    while (i < n) {
      if (text[i] === '\\') {
        i += 2;
        continue;
      }
      if (text[i] === '`') return { close: i, end: i + 1 };
      i++;
    }
    return { close: n, end: n };
  }

  // 普通单/双引号字符串：遇到换行视为未闭合，停在换行前。
  const quote = text[contentStart - 1];
  let i = contentStart;
  while (i < n) {
    const ch = text[i];
    if (ch === '\\') {
      i += 2;
      continue;
    }
    if (ch === quote) return { close: i, end: i + 1 };
    if (ch === '\n') return { close: i, end: i };
    i++;
  }
  return { close: n, end: n };
}

function walk(dir, exts, out) {
  let entries;
  try {
    entries = readdirSync(dir, { withFileTypes: true });
  } catch {
    return;
  }
  for (const entry of entries) {
    const full = join(dir, entry.name);
    if (entry.isDirectory()) {
      if (EXCLUDED_DIRS.has(entry.name)) continue;
      walk(full, exts, out);
    } else if (entry.isFile() && exts.some((ext) => entry.name.endsWith(ext))) {
      out.push(full);
    }
  }
}

function collectFiles(root) {
  const out = [];
  for (const { dir, exts } of SCAN_ROOTS) {
    const abs = resolve(root, dir);
    if (existsSync(abs) && statSync(abs).isDirectory()) walk(abs, exts, out);
  }
  return out.sort((a, b) => a.localeCompare(b));
}

/** 扫描整棵树并返回报告对象。 */
export function extract(root = ROOT) {
  const files = [];
  let total = 0;

  for (const abs of collectFiles(root)) {
    let text;
    try {
      text = readFileSync(abs, 'utf8');
    } catch {
      continue;
    }
    const literals = extractFromText(text);
    if (literals.length === 0) continue;
    files.push({ path: relative(root, abs).split('\\').join('/'), literals });
    total += literals.length;
  }

  files.sort((a, b) => a.path.localeCompare(b.path));
  return { generatedAt: new Date().toISOString(), files, total };
}

function main() {
  const args = process.argv.slice(2);
  let root = ROOT;
  for (let i = 0; i < args.length; i++) {
    if (args[i] === '--root') {
      const value = args[++i];
      if (!value) {
        console.error('--root 缺少路径');
        process.exit(2);
      }
      root = resolve(value);
    } else if (args[i] === '--help' || args[i] === '-h') {
      console.log('usage: node tools/i18n-extract.mjs [--root <dir>]');
      return;
    } else {
      console.error('未知参数: ' + args[i]);
      process.exit(2);
    }
  }

  const report = extract(root);
  const out = resolve(root, REPORT_PATH);
  mkdirSync(dirname(out), { recursive: true });
  writeFileSync(out, JSON.stringify(report, null, 2) + '\n', 'utf8');
  console.log(
    'i18n-extract: ' + report.files.length + ' files, ' + report.total + ' literals -> ' + REPORT_PATH
  );
}

if (process.argv[1] !== undefined && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main();
}
