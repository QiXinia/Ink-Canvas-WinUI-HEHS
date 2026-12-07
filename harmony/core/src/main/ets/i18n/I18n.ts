// @parity src/InkCanvas.Core/Localization/LocalizationService.cs
// 运行门面：解析当前语言并按键取值。模块加载时装载生成的 BUILTIN_TABLES；
// installTables 可在启动引导阶段覆盖。未命中时依次回退 en-US、最后返回 key。
// 注意：本文件依赖 @kit.LocalizationKit，只用于 HAP 运行时；Node 向量不加载它。
import { i18n } from '@kit.LocalizationKit';
import { BUILTIN_TABLES } from './GeneratedStrings';
import { resolveLocale } from './LocaleResolver';
import { formatMessage } from './MessageFormatter';

// HarmonyOS 内置语言（与 parity/i18n/locales.json 一致）。
const HARMONY_BUILTINS: string[] = ['en-US', 'en-GB', 'zh-Hans', 'zh-Hant-HK', 'zh-Hant-TW'];
const FALLBACK_TAG: string = 'en-US';
const RTL_LANGUAGES: string[] = ['ar', 'he', 'fa', 'ur', 'yi', 'dv', 'ps', 'ckb', 'ku'];

// localeTag -> (locKey -> 文本)。模块加载时装载生成的语言表；installTables 可在
// 启动引导阶段覆盖（例如后续导入运行时语言包）。
let TABLES: Record<string, Record<string, string>> = BUILTIN_TABLES;
let current: string = FALLBACK_TAG;

export function installTables(tables: Record<string, Record<string, string>>): void {
  TABLES = tables;
}

function systemLocale(): string {
  try {
    return i18n.System.getSystemLocale();
  } catch (e) {
    return FALLBACK_TAG;
  }
}

function availableLocales(): string[] {
  const result: string[] = [];
  const seen: string[] = [];
  const append = (tag: string): void => {
    const lower = tag.toLowerCase();
    if (seen.indexOf(lower) < 0) {
      seen.push(lower);
      result.push(tag);
    }
  };
  for (let i = 0; i < HARMONY_BUILTINS.length; i++) {
    append(HARMONY_BUILTINS[i]);
  }
  const keys = Object.keys(TABLES);
  for (let i = 0; i < keys.length; i++) {
    append(keys[i]);
  }
  return result;
}

export function setLanguage(tag: string): void {
  current = resolveLocale(tag, availableLocales(), systemLocale(), FALLBACK_TAG);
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
  const table: Record<string, string> | undefined = TABLES[tag];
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
