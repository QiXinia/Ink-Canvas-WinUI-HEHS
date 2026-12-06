// @parity src/InkCanvas.Core/Localization/LocaleResolver.cs
// 纯逻辑：把请求的语言标签解析为可用语言之一。无平台依赖，Node 向量可直接加载。

function normalizeTag(tag: string): string {
  return tag.trim().toLowerCase();
}

// 兼容旧式中文标签到本应用使用的规范标签；未命中返回空串。
function aliasFor(tag: string): string {
  const lower = normalizeTag(tag);
  if (lower === 'zh-cn' || lower === 'zh-sg') {
    return 'zh-Hans';
  }
  if (lower === 'zh-tw') {
    return 'zh-Hant-TW';
  }
  if (lower === 'zh-hk' || lower === 'zh-mo') {
    return 'zh-Hant-HK';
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

function primaryOf(tag: string): string {
  const lower = normalizeTag(tag);
  const dash = lower.indexOf('-');
  return dash < 0 ? lower : lower.substring(0, dash);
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

// 依次尝试：auto→系统语言；精确匹配（忽略大小写）；中文别名；主语言匹配；fallback。
export function resolveLocale(requested: string, available: string[], systemLanguage: string,
  fallback: string = 'en-US'): string {
  const wanted = normalizeTag(requested) === 'auto' ? systemLanguage : requested;
  if (normalizeTag(wanted).length === 0) {
    return fallback;
  }
  const exact = findExact(available, wanted);
  if (exact.length > 0) {
    return exact;
  }
  const alias = aliasFor(wanted);
  if (alias.length > 0) {
    const aliased = findExact(available, alias);
    if (aliased.length > 0) {
      return aliased;
    }
  }
  const primary = findPrimary(available, wanted);
  if (primary.length > 0) {
    return primary;
  }
  return fallback;
}
