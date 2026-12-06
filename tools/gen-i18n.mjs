// 语言目录校验与生成器。
// 用法：node tools/gen-i18n.mjs [--check] [--allow-missing]
//   --check          在内存中重新生成并与已提交产物逐字节比较，漂移时以 1 退出。
//   --allow-missing  允许部分（或全部）语言目录缺失，只校验已存在的目录。
// 目录布局：parity/i18n/catalog/<tag>/*.json，每个 JSON 为扁平的 键 → 字符串 映射。
// 产物：BuiltinStrings.cs / LocKeys.cs / BuiltinLocales.cs / language-packs/* /
//       harmony 的 GeneratedStrings.ts 与 GeneratedKeys.ts / generated-manifest.json。
import { readFileSync, existsSync, readdirSync, statSync, writeFileSync, mkdirSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createHash } from 'node:crypto';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const LOCALES_PATH = 'parity/i18n/locales.json';
const CATALOG_DIR = 'parity/i18n/catalog';
const LANGUAGE_PACKS_DIR = 'language-packs';
const KEY_RE = /^[a-z][A-Za-z0-9]*(\.[a-z][A-Za-z0-9]*)+$/;
const MAX_KEY_LEN = 160;
const MAX_VALUE_LEN = 4000;

// 生成物路径（相对仓库根）。
const OUT_BUILTIN_STRINGS = 'src/InkCanvas.Core/Localization/BuiltinStrings.cs';
const OUT_LOC_KEYS = 'src/InkCanvas.Core/Localization/LocKeys.cs';
const OUT_BUILTIN_LOCALES = 'src/InkCanvas.Core/Localization/BuiltinLocales.cs';
const OUT_ARKTS_STRINGS = 'harmony/core/src/main/ets/i18n/GeneratedStrings.ts';
const OUT_ARKTS_KEYS = 'harmony/core/src/main/ets/i18n/GeneratedKeys.ts';
const OUT_MANIFEST = 'parity/i18n/generated-manifest.json';

const GENERATOR_VERSION = 1;
const HARMONY_BUILTINS = ['en-US', 'en-GB', 'zh-Hans', 'zh-Hant-HK', 'zh-Hant-TW'];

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

// ---------------------------------------------------------------------------
// 生成
// ---------------------------------------------------------------------------

function compareKeys(a, b) {
  return a < b ? -1 : a > b ? 1 : 0;
}

/** 某语言的 键 → 值 条目，按键排序。 */
function sortedStrings(cat) {
  if (!cat) return [];
  return [...cat.strings.entries()]
    .map(([key, entry]) => [key, entry.value])
    .sort((a, b) => compareKeys(a[0], b[0]));
}

/** 有目录的语言 tag，按 locales.json 文件顺序。 */
function presentTags(catalog) {
  return [...catalog.catalogs.keys()];
}

function csString(value) {
  let out = '';
  for (let i = 0; i < value.length; i++) {
    const ch = value[i];
    const code = value.charCodeAt(i);
    if (ch === '\\') out += '\\\\';
    else if (ch === '"') out += '\\"';
    else if (ch === '\n') out += '\\n';
    else if (ch === '\r') out += '\\r';
    else if (ch === '\t') out += '\\t';
    else if (code < 0x20 || code === 0x7f || (code >= 0xd800 && code <= 0xdfff)) {
      out += '\\u' + code.toString(16).padStart(4, '0');
    } else {
      out += ch;
    }
  }
  return '"' + out + '"';
}

function tsString(value) {
  let out = '';
  for (let i = 0; i < value.length; i++) {
    const ch = value[i];
    const code = value.charCodeAt(i);
    if (ch === '\\') out += '\\\\';
    else if (ch === "'") out += "\\'";
    else if (ch === '\n') out += '\\n';
    else if (ch === '\r') out += '\\r';
    else if (ch === '\t') out += '\\t';
    else if (code < 0x20 || code === 0x7f || code === 0x2028 || code === 0x2029) {
      out += '\\u' + code.toString(16).padStart(4, '0');
    } else {
      out += ch;
    }
  }
  return "'" + out + "'";
}

function pascalSegment(segment) {
  const cleaned = segment.replace(/[^A-Za-z0-9]/g, '_');
  if (cleaned.length === 0) return '_';
  return cleaned.charAt(0).toUpperCase() + cleaned.slice(1);
}

function baseIdentifier(key) {
  return key.split('.').map(pascalSegment).join('_');
}

/** 键 → 常量标识符，碰撞时追加 _2、_3。 */
function keyIdentifiers(entries) {
  const used = new Set();
  const result = [];
  for (const [key] of entries) {
    const base = baseIdentifier(key);
    let candidate = base;
    let suffix = 2;
    while (used.has(candidate)) {
      candidate = base + '_' + suffix;
      suffix++;
    }
    used.add(candidate);
    result.push({ key, identifier: candidate });
  }
  return result;
}

function tagFieldName(tag, used) {
  const base = tag.split(/[^A-Za-z0-9]+/)
    .filter((part) => part.length > 0)
    .map((part) => part.charAt(0).toUpperCase() + part.slice(1))
    .join('_') || 'Locale';
  let candidate = base;
  let suffix = 2;
  while (used.has(candidate)) {
    candidate = base + '_' + suffix;
    suffix++;
  }
  used.add(candidate);
  return candidate;
}

function jsonPretty(obj) {
  return JSON.stringify(obj, null, 2) + '\n';
}

function buildBuiltinStringsCs(catalog, baselineTag) {
  const enUs = sortedStrings(catalog.catalogs.get(baselineTag));
  const present = presentTags(catalog);
  const others = present.filter((tag) => tag !== baselineTag);
  const usedFields = new Set(['EnUs', 'EmptyTable']);
  const fields = new Map();
  for (const tag of others) fields.set(tag, tagFieldName(tag, usedFields));

  const lines = [];
  lines.push('// <auto-generated />');
  lines.push('// Generated by tools/gen-i18n.mjs from parity/i18n/catalog. Do not edit by hand.');
  lines.push('');
  lines.push('namespace InkCanvas.Core.Localization;');
  lines.push('');
  lines.push('/// <summary>Built-in UI string tables generated from <c>parity/i18n/catalog</c>.</summary>');
  lines.push('public static class BuiltinStrings');
  lines.push('{');
  lines.push('    /// <summary>English (United States) baseline strings, sorted by key.</summary>');
  lines.push('    public static IReadOnlyDictionary<string, string> EnUs { get; } =');
  lines.push('        new Dictionary<string, string>(StringComparer.Ordinal)');
  lines.push('        {');
  for (const [key, value] of enUs) {
    lines.push('            [' + csString(key) + '] = ' + csString(value) + ',');
  }
  lines.push('        };');
  lines.push('');
  lines.push('    private static readonly IReadOnlyDictionary<string, string> EmptyTable =');
  lines.push('        new Dictionary<string, string>(StringComparer.Ordinal);');

  for (const tag of others) {
    lines.push('');
    lines.push('    private static readonly IReadOnlyDictionary<string, string> ' + fields.get(tag) + ' =');
    lines.push('        new Dictionary<string, string>(StringComparer.Ordinal)');
    lines.push('        {');
    for (const [key, value] of sortedStrings(catalog.catalogs.get(tag))) {
      lines.push('            [' + csString(key) + '] = ' + csString(value) + ',');
    }
    lines.push('        };');
  }

  lines.push('');
  lines.push('    /// <summary>Returns the built-in table for <paramref name="tag"/>, or an empty table.</summary>');
  lines.push('    public static IReadOnlyDictionary<string, string> For(string tag)');
  lines.push('    {');
  lines.push('        return tag switch');
  lines.push('        {');
  lines.push('            ' + csString(baselineTag) + ' => EnUs,');
  for (const tag of others) {
    lines.push('            ' + csString(tag) + ' => ' + fields.get(tag) + ',');
  }
  lines.push('            _ => EmptyTable,');
  lines.push('        };');
  lines.push('    }');
  lines.push('}');
  lines.push('');
  return lines.join('\n');
}

function buildLocKeysCs(entries) {
  const lines = [];
  lines.push('// <auto-generated />');
  lines.push('// Generated by tools/gen-i18n.mjs from parity/i18n/catalog. Do not edit by hand.');
  lines.push('');
  lines.push('namespace InkCanvas.Core.Localization;');
  lines.push('');
  lines.push('/// <summary>String keys generated from the en-US catalog.</summary>');
  lines.push('public static class LocKeys');
  lines.push('{');
  for (const { key, identifier } of keyIdentifiers(entries)) {
    lines.push('    public const string ' + identifier + ' = ' + csString(key) + ';');
  }
  lines.push('}');
  lines.push('');
  return lines.join('\n');
}

function buildBuiltinLocalesCs(catalog) {
  const lines = [];
  lines.push('// <auto-generated />');
  lines.push('// Generated by tools/gen-i18n.mjs from parity/i18n/locales.json. Do not edit by hand.');
  lines.push('');
  lines.push('namespace InkCanvas.Core.Localization;');
  lines.push('');
  lines.push('/// <summary>Metadata for one built-in locale, mirroring <c>parity/i18n/locales.json</c>.</summary>');
  lines.push('public sealed record BuiltinLocale(');
  lines.push('    string Tag,');
  lines.push('    string DisplayName,');
  lines.push('    string NativeName,');
  lines.push('    bool Windows,');
  lines.push('    bool Harmony,');
  lines.push('    bool Rtl,');
  lines.push('    string WindowsFont,');
  lines.push('    string HarmonyFont,');
  lines.push('    string PackId);');
  lines.push('');
  lines.push('/// <summary>All locales from <c>parity/i18n/locales.json</c>, in file order.</summary>');
  lines.push('public static class BuiltinLocales');
  lines.push('{');
  lines.push('    public static IReadOnlyList<BuiltinLocale> All { get; } =');
  lines.push('        new BuiltinLocale[]');
  lines.push('        {');
  for (const entry of catalog.meta.locales) {
    const builtIn = entry.builtIn || {};
    const fonts = entry.fonts || {};
    const packId = entry.packId === null || entry.packId === undefined
      ? 'null'
      : csString(String(entry.packId));
    lines.push(
      '            new(' +
      csString(entry.tag) + ', ' +
      csString(entry.displayName || entry.tag) + ', ' +
      csString(entry.nativeName || entry.displayName || entry.tag) + ', ' +
      (builtIn.windows ? 'true' : 'false') + ', ' +
      (builtIn.harmony ? 'true' : 'false') + ', ' +
      (entry.rtl ? 'true' : 'false') + ', ' +
      csString(fonts.windows || '') + ', ' +
      csString(fonts.harmony || '') + ', ' +
      packId + '),'
    );
  }
  lines.push('        };');
  lines.push('}');
  lines.push('');
  return lines.join('\n');
}

function buildGeneratedStringsTs(catalog) {
  const present = presentTags(catalog);
  const tags = HARMONY_BUILTINS.filter((tag) => present.includes(tag));
  const lines = [];
  lines.push('// @parity src/InkCanvas.Core/Localization/BuiltinStrings.cs');
  lines.push('// Generated by tools/gen-i18n.mjs from parity/i18n/catalog. Do not edit by hand.');
  lines.push('');
  lines.push('export const BUILTIN_TABLES: Record<string, Record<string, string>> = {');
  for (let i = 0; i < tags.length; i++) {
    const tag = tags[i];
    lines.push('  ' + tsString(tag) + ': {');
    for (const [key, value] of sortedStrings(catalog.catalogs.get(tag))) {
      lines.push('    ' + tsString(key) + ': ' + tsString(value) + ',');
    }
    lines.push('  },');
  }
  lines.push('};');
  lines.push('');
  return lines.join('\n');
}

function buildGeneratedKeysTs(entries) {
  const lines = [];
  lines.push('// @parity src/InkCanvas.Core/Localization/LocKeys.cs');
  lines.push('// Generated by tools/gen-i18n.mjs from parity/i18n/catalog. Do not edit by hand.');
  lines.push('');
  lines.push('export const K = {');
  for (const { key, identifier } of keyIdentifiers(entries)) {
    lines.push('  ' + identifier + ': ' + tsString(key) + ',');
  }
  lines.push('} as const;');
  lines.push('');
  return lines.join('\n');
}

function buildLanguagePackOutputs(catalog, baselineTag) {
  const outputs = [];
  for (const entry of catalog.meta.locales) {
    if (entry.tag === baselineTag) continue;
    const cat = catalog.catalogs.get(entry.tag);
    if (!cat) continue;
    if (entry.packId === null || entry.packId === undefined || entry.packId === '') {
      throw new Error('语言 ' + entry.tag + ' 有目录但 locales.json 未提供 packId');
    }
    const packDir = LANGUAGE_PACKS_DIR + '/' + entry.packId;
    const manifest = {
      Id: entry.packId,
      Name: entry.nativeName || entry.displayName || entry.tag,
      Locale: entry.tag,
      Version: '1.0.0',
      ApiVersion: 1,
      Strings: 'strings.json',
    };
    outputs.push({ path: packDir + '/langpack.json', content: jsonPretty(manifest) });
    const strings = {};
    for (const [key, value] of sortedStrings(cat)) strings[key] = value;
    outputs.push({ path: packDir + '/strings.json', content: jsonPretty(strings) });
  }
  return outputs;
}

function canonicalMergedJson(entries) {
  const obj = {};
  for (const [key, value] of entries) obj[key] = value;
  return JSON.stringify(obj);
}

function buildManifestJson(catalog, baselineTag) {
  const entries = sortedStrings(catalog.catalogs.get(baselineTag));
  const hash = createHash('sha256').update(canonicalMergedJson(entries), 'utf8').digest('hex');
  return jsonPretty({
    generatorVersion: GENERATOR_VERSION,
    locales: presentTags(catalog),
    keys: entries.length,
    hash,
  });
}

/** 计算全部生成物（路径相对仓库根，内容为最终字节）。 */
function buildOutputs(catalog, baselineTag) {
  const entries = sortedStrings(catalog.catalogs.get(baselineTag));
  const outputs = [
    { path: OUT_BUILTIN_STRINGS, content: buildBuiltinStringsCs(catalog, baselineTag) },
    { path: OUT_LOC_KEYS, content: buildLocKeysCs(entries) },
    { path: OUT_BUILTIN_LOCALES, content: buildBuiltinLocalesCs(catalog) },
  ];
  outputs.push(...buildLanguagePackOutputs(catalog, baselineTag));
  outputs.push({ path: OUT_ARKTS_STRINGS, content: buildGeneratedStringsTs(catalog) });
  outputs.push({ path: OUT_ARKTS_KEYS, content: buildGeneratedKeysTs(entries) });
  outputs.push({ path: OUT_MANIFEST, content: buildManifestJson(catalog, baselineTag) });
  return outputs;
}

/**
 * 校验并生成。check=true 时只在内存中生成后与磁盘逐字节比较，不写文件。
 * 返回 { ok, check, allowMissing, errors, drift, summary, wrote }。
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
    return { ok: false, check, allowMissing, errors, drift: [], summary, wrote: [] };
  }

  let outputs;
  try {
    outputs = buildOutputs(catalog, baselineTag);
  } catch (err) {
    return {
      ok: false,
      check,
      allowMissing,
      errors: ['<generate>: ' + err.message],
      drift: [],
      summary,
      wrote: [],
    };
  }

  if (check) {
    const drift = [];
    for (const output of outputs) {
      const abs = resolve(root, output.path);
      if (!existsSync(abs)) {
        drift.push(output.path + ' (missing)');
        continue;
      }
      if (readFileSync(abs, 'utf8') !== output.content) {
        drift.push(output.path + ' (out of date)');
      }
    }
    return { ok: drift.length === 0, check, allowMissing, errors: [], drift, summary, wrote: [] };
  }

  for (const output of outputs) {
    const abs = resolve(root, output.path);
    mkdirSync(dirname(abs), { recursive: true });
    writeFileSync(abs, output.content, 'utf8');
  }
  return {
    ok: true,
    check,
    allowMissing,
    errors: [],
    drift: [],
    summary,
    wrote: outputs.map((output) => output.path),
  };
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
    if (result.errors.length > 0) {
      console.error('gen-i18n FAILED (' + result.errors.length + '):');
      for (const error of result.errors) console.error(' - ' + error);
    }
    if (result.drift.length > 0) {
      console.error('gen-i18n --check FAILED: 生成物与目录漂移 (' + result.drift.length + '):');
      for (const drift of result.drift) console.error(' - ' + drift);
      console.error('运行 node tools/gen-i18n.mjs 重新生成并提交。');
    }
    process.exit(1);
  }

  const summary = result.summary;
  if (summary.empty) {
    console.log('gen-i18n: no locales/catalog yet (--allow-missing); nothing to generate');
  } else {
    const suffix = summary.missing.length > 0 ? ', missing ' + summary.missing.join(',') : '';
    console.log(
      'gen-i18n ' + (check ? '--check ' : '') + 'OK (locales ' + summary.present + '/' +
      summary.declared + ', keys ' + summary.keys + suffix + ')'
    );
  }
  if (check) {
    console.log('gen-i18n --check: ' + (summary.empty ? 0 : 'all generated files up to date'));
  } else {
    console.log('gen-i18n: wrote ' + result.wrote.length + ' files');
    for (const path of result.wrote) console.log(' - ' + path);
  }
}

if (process.argv[1] !== undefined && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main();
}
