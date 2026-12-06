// 语言目录校验与生成器骨架（Task 1）。
// 用法：node tools/gen-i18n.mjs [--check] [--allow-missing]
//   --check          只校验语言目录，不写任何生成物。
//   --allow-missing  允许部分（或全部）语言目录缺失，只校验已存在的目录并以 0 退出。
// 目录布局：parity/i18n/catalog/<tag>/*.json，每个 JSON 为扁平的 键 → 字符串 映射。
import { readFileSync, existsSync, readdirSync, statSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const LOCALES_PATH = 'parity/i18n/locales.json';
const CATALOG_DIR = 'parity/i18n/catalog';
const KEY_RE = /^[a-z][A-Za-z0-9]*(\.[a-z][A-Za-z0-9]*)+$/;
const MAX_KEY_LEN = 160;
const MAX_VALUE_LEN = 4000;

/**
 * 读取 locales.json 与 catalog/<tag>/*.json。
 * 缺失的语言目录收集到 missing，未登记的目录收集到 extraDirs。
 */
export function loadCatalog(root = ROOT) {
  const localesFile = resolve(root, LOCALES_PATH);
  if (!existsSync(localesFile)) {
    throw new Error('缺少语言元数据: ' + LOCALES_PATH);
  }
  let meta;
  try {
    meta = JSON.parse(readFileSync(localesFile, 'utf8'));
  } catch (err) {
    throw new Error(LOCALES_PATH + ' JSON 解析失败: ' + err.message);
  }
  if (!meta || !Array.isArray(meta.locales)) {
    throw new Error(LOCALES_PATH + ' 缺少 locales 数组');
  }
  const declaredTags = new Set();
  for (const entry of meta.locales) {
    if (!entry || typeof entry.tag !== 'string' || entry.tag.length === 0) {
      throw new Error(LOCALES_PATH + ' 存在缺少 tag 的条目');
    }
    if (declaredTags.has(entry.tag)) {
      throw new Error(LOCALES_PATH + ' 语言 tag 重复: ' + entry.tag);
    }
    declaredTags.add(entry.tag);
  }

  const catalogDir = resolve(root, CATALOG_DIR);
  const catalogDirExists = existsSync(catalogDir);
  const catalogs = new Map();
  const missing = [];
  const extraDirs = [];

  if (!catalogDirExists) {
    for (const tag of declaredTags) missing.push(tag);
    return { root, meta, declaredTags, catalogDir, catalogDirExists, catalogs, missing, extraDirs };
  }

  for (const entry of readdirSync(catalogDir, { withFileTypes: true })) {
    if (entry.isDirectory() && !declaredTags.has(entry.name)) extraDirs.push(entry.name);
  }

  for (const tag of declaredTags) {
    const dir = resolve(catalogDir, tag);
    if (!existsSync(dir) || !statSync(dir).isDirectory()) {
      missing.push(tag);
      continue;
    }
    catalogs.set(tag, loadLocaleDir(tag, dir));
  }

  return { root, meta, declaredTags, catalogDir, catalogDirExists, catalogs, missing, extraDirs };
}

function loadLocaleDir(tag, dir) {
  const result = {
    tag,
    dir,
    strings: new Map(),
    files: [],
    invalidEntries: [],
    parseErrors: [],
    topLevelErrors: [],
    duplicates: [],
    badValues: [],
  };
  const fileNames = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.isDirectory()) {
      result.invalidEntries.push(entry.name + '/');
      continue;
    }
    if (!entry.name.toLowerCase().endsWith('.json')) {
      result.invalidEntries.push(entry.name);
      continue;
    }
    fileNames.push(entry.name);
  }
  fileNames.sort();

  for (const name of fileNames) {
    result.files.push(name);
    let obj;
    try {
      obj = JSON.parse(readFileSync(resolve(dir, name), 'utf8'));
    } catch (err) {
      result.parseErrors.push({ file: name, message: err.message });
      continue;
    }
    if (obj === null || typeof obj !== 'object' || Array.isArray(obj)) {
      result.topLevelErrors.push({ file: name });
      continue;
    }
    for (const [key, value] of Object.entries(obj)) {
      if (typeof value !== 'string') {
        result.badValues.push({ key, type: typeof value, file: name });
        continue;
      }
      if (result.strings.has(key)) {
        const previous = result.strings.get(key);
        result.duplicates.push({ key, files: [previous.file, name] });
      }
      result.strings.set(key, { value, file: name });
    }
  }
  return result;
}

/**
 * 校验目录结构、键格式、值与占位符一致性。
 * 返回错误字符串数组；每条格式为 `<locale>: <key>: <原因>`。
 */
export function validateCatalog(catalog, options = {}) {
  const allowMissing = !!options.allowMissing;
  const errors = [];
  const baselineTag = typeof catalog.meta.fallback === 'string' ? catalog.meta.fallback : 'en-US';
  const existing = [...catalog.catalogs.keys()];

  if (existing.length === 0) {
    if (!allowMissing) {
      errors.push(
        baselineTag + ': <catalog>: no locales/catalog found — ' + CATALOG_DIR +
        ' 为空（可用 --allow-missing 跳过）'
      );
    }
    return errors;
  }

  if (!allowMissing) {
    for (const tag of catalog.missing) {
      errors.push(tag + ': <catalog>: 缺少语言目录 ' + CATALOG_DIR + '/' + tag);
    }
  }
  for (const dirName of catalog.extraDirs) {
    errors.push(dirName + ': <catalog>: locales.json 未登记该语言目录');
  }

  for (const [tag, cat] of catalog.catalogs) {
    for (const entry of cat.invalidEntries) {
      errors.push(tag + ': <catalog>: 语言目录只允许 .json 文件（发现 ' + entry + '）');
    }
    for (const p of cat.parseErrors) {
      errors.push(tag + ': <catalog>: ' + p.file + ' JSON 解析失败: ' + p.message);
    }
    for (const t of cat.topLevelErrors) {
      errors.push(tag + ': <catalog>: ' + t.file + ' JSON 顶层必须是对象');
    }
    for (const d of cat.duplicates) {
      errors.push(tag + ': ' + d.key + ': 重复定义（' + d.files.join(', ') + '）');
    }
    for (const b of cat.badValues) {
      errors.push(tag + ': ' + b.key + ': 值必须是字符串（' + b.file + ' 中实际为 ' + b.type + '）');
    }
    for (const [key, { value }] of cat.strings) {
      if (!KEY_RE.test(key)) {
        errors.push(tag + ': ' + key + ': 键格式非法（应为小写点分标识符）');
      } else if (key.length > MAX_KEY_LEN) {
        errors.push(tag + ': ' + key + ': 键长度 ' + key.length + ' 超过 ' + MAX_KEY_LEN);
      }
      if (value.length > MAX_VALUE_LEN) {
        errors.push(tag + ': ' + key + ': 值长度 ' + value.length + ' 超过 ' + MAX_VALUE_LEN);
      }
    }
  }

  const baseline = catalog.catalogs.get(baselineTag);
  if (!baseline) {
    if (!allowMissing) {
      errors.push(baselineTag + ': <catalog>: 缺少基线语言目录，无法校验键集合');
    }
    return errors;
  }
  if (baseline.strings.size === 0) {
    errors.push(baselineTag + ': <catalog>: 基线键集合为空');
    return errors;
  }

  for (const [tag, cat] of catalog.catalogs) {
    if (tag === baselineTag) continue;
    for (const key of baseline.strings.keys()) {
      if (!cat.strings.has(key)) {
        errors.push(tag + ': ' + key + ': 缺少键（' + baselineTag + ' 中存在）');
      }
    }
    for (const key of cat.strings.keys()) {
      if (!baseline.strings.has(key)) {
        errors.push(tag + ': ' + key + ': 多余键（' + baselineTag + ' 中不存在）');
        continue;
      }
      const baselineValue = baseline.strings.get(key).value;
      const localeValue = cat.strings.get(key).value;
      const baselineArgs = placeholders(baselineValue);
      const localeArgs = placeholders(localeValue);
      if (!sameSet(baselineArgs, localeArgs)) {
        errors.push(
          tag + ': ' + key + ': 占位符不一致（' + baselineTag + ': ' + formatSet(baselineArgs) +
          ' vs ' + tag + ': ' + formatSet(localeArgs) + '）'
        );
      }
    }
  }

  return errors;
}

function placeholders(value) {
  const set = new Set();
  const re = /\{(\d+)\}/g;
  let match;
  while ((match = re.exec(value)) !== null) set.add(match[1]);
  return set;
}

function sameSet(a, b) {
  if (a.size !== b.size) return false;
  for (const item of a) if (!b.has(item)) return false;
  return true;
}

function formatSet(set) {
  if (set.size === 0) return '∅';
  return [...set].sort((x, y) => Number(x) - Number(y)).map((n) => '{' + n + '}').join(',');
}

/**
 * 校验目录；check=true 时仅校验不写生成物。
 * Task 1 只提供骨架：非 check 模式校验通过后也暂不写任何生成物。
 * 返回 { ok, check, allowMissing, errors, summary }。
 */
export function generate(options = {}) {
  const root = options.root ? resolve(options.root) : ROOT;
  const check = !!options.check;
  const allowMissing = !!options.allowMissing;
  const catalog = loadCatalog(root);
  const errors = validateCatalog(catalog, { allowMissing });
  const baselineTag = typeof catalog.meta.fallback === 'string' ? catalog.meta.fallback : 'en-US';
  const baseline = catalog.catalogs.get(baselineTag);
  const summary = {
    declared: catalog.declaredTags.size,
    present: catalog.catalogs.size,
    missing: catalog.missing.slice(),
    baseline: baselineTag,
    keys: baseline ? baseline.strings.size : 0,
    empty: catalog.catalogs.size === 0,
  };
  if (errors.length > 0) {
    return { ok: false, check, allowMissing, errors, summary };
  }
  return { ok: true, check, allowMissing, errors, summary, wrote: [] };
}

function main() {
  const args = process.argv.slice(2);
  let check = false;
  let allowMissing = false;
  for (const arg of args) {
    if (arg === '--check') {
      check = true;
    } else if (arg === '--allow-missing') {
      allowMissing = true;
    } else if (arg === '--help' || arg === '-h') {
      console.log('usage: node tools/gen-i18n.mjs [--check] [--allow-missing]');
      return;
    } else {
      console.error('未知参数: ' + arg);
      process.exit(2);
    }
  }

  let result;
  try {
    result = generate({ check, allowMissing });
  } catch (err) {
    console.error('gen-i18n FAILED: ' + err.message);
    process.exit(1);
  }

  if (!result.ok) {
    console.error('gen-i18n FAILED (' + result.errors.length + '):');
    for (const error of result.errors) console.error(' - ' + error);
    process.exit(1);
  }

  const summary = result.summary;
  if (summary.empty) {
    console.log('gen-i18n: no locales/catalog yet (--allow-missing); nothing to validate');
  } else {
    const suffix = summary.missing.length > 0 ? ', missing ' + summary.missing.join(',') : '';
    console.log(
      'gen-i18n ' + (check ? '--check ' : '') + 'OK (locales ' + summary.present + '/' +
      summary.declared + ', keys ' + summary.keys + suffix + ')'
    );
  }
  if (!check) {
    console.log('gen-i18n: skeleton only — no generated artifacts written in Task 1');
  }
}

if (process.argv[1] !== undefined && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main();
}
