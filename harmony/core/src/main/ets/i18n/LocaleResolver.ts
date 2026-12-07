// @parity src/InkCanvas.Core/Localization/LocaleResolver.cs
// 纯逻辑：把请求的语言标签解析为可用语言之一。无平台依赖，Node 向量可直接加载。
// 顺序与 C# 一致：auto→系统语言；精确匹配（忽略大小写）；中文按脚本匹配（简体/繁体
// 绝不互相替代）；es-419 仅精确匹配；其余按主语言匹配；最后 fallback。

function normalizeTag(tag: string): string {
  return tag.trim().toLowerCase();
}

// 中文地区别名（与 C# ChineseAliases 一致），键为小写。
const CHINESE_ALIASES: Record<string, string> = {
  'zh-cn': 'zh-Hans',
  'zh-sg': 'zh-Hans',
  'zh-tw': 'zh-Hant-TW',
  'zh-hk': 'zh-Hant-HK',
  'zh-mo': 'zh-Hant-HK'
};

// 返回中文脚本 'Hans'/'Hant'；非中文返回空串。地区标签经别名递归得到脚本。
function chineseScript(tag: string): string {
  const lower = normalizeTag(tag);
  if (lower.startsWith('zh-hans')) {
    return 'Hans';
  }
  if (lower.startsWith('zh-hant')) {
    return 'Hant';
  }
  const keys = Object.keys(CHINESE_ALIASES);
  for (let i = 0; i < keys.length; i++) {
    const key = keys[i];
    if (lower === key || lower.startsWith(key + '-')) {
      return chineseScript(CHINESE_ALIASES[key]);
    }
  }
  return '';
}

function findExact(available: string[], tag: string): string {
  const lower = normalizeTag(tag);
  for (let i = 0; i < available.length; i++) {
    if (normalizeTag(available[i]) === lower) {
      return available[i];
    }
  }
  return '';
}

// 只在同名脚本的可用语言中匹配（zh-Hant* 只对 zh-Hant*），避免简繁互替。
function findChineseScript(available: string[], script: string): string {
  const prefix = 'zh-' + script.toLowerCase();
  for (let i = 0; i < available.length; i++) {
    if (normalizeTag(available[i]).startsWith(prefix)) {
      return available[i];
    }
  }
  return '';
}

function primaryOf(tag: string): string {
  const lower = normalizeTag(tag);
  const dash = lower.indexOf('-');
  return dash <= 0 ? lower : lower.substring(0, dash);
}

function findPrimary(available: string[], tag: string): string {
  const primary = primaryOf(tag);
  if (primary.length === 0) {
    return '';
  }
  for (let i = 0; i < available.length; i++) {
    if (primaryOf(available[i]) === primary) {
      return available[i];
    }
  }
  return '';
}

export function resolveLocale(requested: string, available: string[], systemLanguage: string,
  fallback: string = 'en-US'): string {
  const request = normalizeTag(requested);
  const wanted = request.length === 0 || request === 'auto' ? systemLanguage : requested;
  const lowerWanted = normalizeTag(wanted);
  if (lowerWanted.length === 0) {
    return fallback;
  }
  const exact = findExact(available, wanted);
  if (exact.length > 0) {
    return exact;
  }
  const script = chineseScript(wanted);
  if (script.length > 0) {
    const alias = CHINESE_ALIASES[lowerWanted] as string | undefined;
    if (alias !== undefined) {
      const aliased = findExact(available, alias);
      if (aliased.length > 0) {
        return aliased;
      }
    }
    const byScript = findChineseScript(available, script);
    if (byScript.length > 0) {
      return byScript;
    }
    return fallback;
  }
  // 拉丁美洲西语只接受精确匹配，不能退化为 es-ES。
  if (lowerWanted === 'es-419') {
    return fallback;
  }
  const primary = findPrimary(available, wanted);
  if (primary.length > 0) {
    return primary;
  }
  return fallback;
}
