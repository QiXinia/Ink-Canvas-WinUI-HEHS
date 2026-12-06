// @parity src/InkCanvas.Core/Localization/MessageFormatter.cs
// 纯逻辑：只替换 {0}..{9} 形式的占位符，越界索引保留原样；不做 {{ }} 转义。

export function formatMessage(template: string, args: string[]): string {
  let result = '';
  let i = 0;
  while (i < template.length) {
    const ch = template.charAt(i);
    if (ch === '{' && i + 2 < template.length && template.charAt(i + 2) === '}') {
      const digit = template.charAt(i + 1);
      if (digit >= '0' && digit <= '9') {
        const index = digit.charCodeAt(0) - 48;
        if (index < args.length) {
          result += args[index];
        } else {
          result += template.substring(i, i + 3);
        }
        i += 3;
        continue;
      }
    }
    result += ch;
    i += 1;
  }
  return result;
}
