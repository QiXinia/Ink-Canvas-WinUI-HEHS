// @parity src/InkCanvas.Core/Localization/LocalizationService.cs
// 运行门面：解析当前语言并按键取值。模块加载时装载生成的 BUILTIN_TABLES；
// installTables 可在启动引导阶段覆盖。未命中时依次回退 en-US、最后返回 key。
// 注意：本文件依赖 @kit.LocalizationKit，只用于 HAP 运行时；Node 向量不加载它。
import { i18n } from '@kit.LocalizationKit';
import { BUILTIN_TABLES, LANGUAGE_NAMES } from './GeneratedStrings';
import { resolveLocale } from './LocaleResolver';
import { formatMessage } from './MessageFormatter';

export function languageTags(): string[] {
  return Object.keys(LANGUAGE_NAMES);
}

export function languageNativeName(tag: string): string {
  return LANGUAGE_NAMES[tag] ?? tag;
}

const FALLBACK_TAG: string = 'en-US';
const RTL_LANGUAGES: string[] = ['ar', 'he', 'fa', 'ur', 'yi', 'dv', 'ps', 'ckb', 'ku'];

// localeTag -> (locKey -> 文本)。模块加载时装载生成的语言表；installTables 可在
// 启动引导阶段覆盖（例如后续导入运行时语言包）。
let TABLES: Record<string, Record<string, string>> = BUILTIN_TABLES;
let current: string = FALLBACK_TAG;
let packTag: string = '';
let pack: Record<string, string> = {};

export function installTables(tables: Record<string, Record<string, string>>): void {
  TABLES = tables;
  packTag = '';
  pack = {};
}

function systemLocale(): string {
  try {
    return i18n.System.getSystemLocale();
  } catch (e) {
    return FALLBACK_TAG;
  }
}

function availableLocales(includePacks: boolean): string[] {
  const result: string[] = [];
  const seen: string[] = [];
  const append = (tag: string): void => {
    const lower = tag.toLowerCase();
    if (seen.indexOf(lower) < 0) {
      seen.push(lower);
      result.push(tag);
    }
  };
  if (includePacks) {
    const bundled = languageTags();
    for (let i = 0; i < bundled.length; i++) {
      append(bundled[i]);
    }
  }
  const keys = Object.keys(TABLES);
  for (let i = 0; i < keys.length; i++) {
    append(keys[i]);
  }
  return result;
}

// Resolve the tag before opening any raw file. Only one non-built-in table lives
// alongside the compiled tables, shared by the board and its floating toolbar.
export function setLanguage(tag: string, readPack?: (locale: string) => string): void {
  const resolved = resolveLocale(tag, availableLocales(readPack !== undefined), systemLocale(), FALLBACK_TAG);
  if (resolved === packTag) {
    current = resolved;
    return;
  }
  packTag = '';
  pack = {};
  if (TABLES[resolved] !== undefined) {
    current = resolved;
    return;
  }
  current = FALLBACK_TAG;
  if (readPack === undefined || LANGUAGE_NAMES[resolved] === undefined) {
    return;
  }
  try {
    const data = JSON.parse(readPack(resolved)) as Record<string, string>;
    const keys = Object.keys(data);
    if (keys.length === 0 || Array.isArray(data) || typeof data !== 'object') {
      return;
    }
    for (let i = 0; i < keys.length; i++) {
      if (typeof data[keys[i]] !== 'string') {
        return;
      }
    }
    pack = data;
    packTag = resolved;
    current = resolved;
  } catch (e) {
    // The compiled English table stays available even if the raw file is damaged.
  }
}

export function currentLanguage(): string {
  return current;
}

export function isRightToLeft(): boolean {
  const lower = current.toLowerCase();
  const dash = lower.indexOf('-');
  const primary = dash < 0 ? lower : lower.substring(0, dash);
  return RTL_LANGUAGES.indexOf(primary) >= 0;
}

function lookup(tag: string, key: string): string {
  const table: Record<string, string> | undefined = tag === packTag ? pack : TABLES[tag];
  if (table === undefined) {
    return '';
  }
  const value: string | undefined = table[key];
  return value === undefined ? '' : value;
}

export function t(key: string, ...args: (string | number)[]): string {
  const values: string[] = [];
  for (let i = 0; i < args.length; i++) {
    values.push(String(args[i]));
  }
  let template = lookup(current, key);
  if (template.length === 0 && current !== FALLBACK_TAG) {
    template = lookup(FALLBACK_TAG, key);
  }
  if (template.length === 0) {
    return key;
  }
  return formatMessage(template, values);
}
